using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Newtonsoft.Json;
using UnityEngine.Networking;
using System.Text;

/// <summary>
/// This script handles the communication with the LLM model,
/// It also works as a central hub for:
///     Controling character states
///     Calling Text-to-Speech methods
///     Reenabling transcription recording upon errors or when the response is complete
/// </summary>
public class LLMDialogueManager : MonoBehaviour
{
    [Header("Model Settings")]
    [SerializeField] private DialogueProvider provider;
    [SerializeField] private string chosenModel = "gpt-4o";
    [SerializeField] private string grokModel = "grok-4.7";
    [SerializeField] private string ollamaModel = "";
    [SerializeField] private bool textOnly;

    [Header("Custom API")]
    [SerializeField] private string customEndpoint = "";
    [SerializeField] private string customModel = "";
    [SerializeField] private bool customJsonMode;
    [SerializeField] private bool customUseApiKey;
    [SerializeField] private string customKeyHeader = "Authorization";
    [SerializeField] private string customKeyPrefix = "Bearer ";
    [SerializeField] private CustomDialogueAdapter customAdapter;

    private List<string> localModels = new List<string>();
    private Vector2 modelScroll;
    private bool refreshing;
    private string modelStatus = "";
    public bool TextOnly => textOnly;
    private bool pending;
    private int session;
    private string input = "";
    private string preview = "";
    private string Model => provider == DialogueProvider.Grok ? grokModel :
        provider == DialogueProvider.Ollama ? ollamaModel :
        provider == DialogueProvider.Custom ? customModel : chosenModel;

    [Header("Conversation")]
    // Maximum number of completed turns to keep in the conversation history
    [SerializeField] private int conversationLimit = 10;
    [SerializeField] private int tokenLimit = 400;

    // Keep the system prompt followed by complete user/assistant pairs.
    private List<Message> conversationHistory = new List<Message>();

    [Space]
    [Header("Dialogue Settings")]
    // Define the JSON schema for structured response
    [SerializeField] private string jsonSchema = @"{
        ""name"": ""message_response"",
        ""schema"": {
            ""type"": ""object"",
            ""properties"": {
                ""content"": {
                    ""type"": ""string"",
                    ""description"": ""The content of the response message.""
                },
                ""emotion"": {
                    ""type"": ""string"",
                    ""description"": ""The emotion conveyed by the response."",
                    ""enum"": [
                        ""happy"",
                        ""sad"",
                        ""angry"",
                        ""surprised"",
                        ""confused"",
                        ""neutral""
                    ]
                }
            },
            ""required"": [
                ""content"",
                ""emotion""
            ],
            ""additionalProperties"": false
        },
        ""strict"": true
    }";
    [SerializeField] private SystemPromptAsset systemPromptAsset;
    private string systemPrompt;

    private bool canGenerateDialogue = true;

    public delegate void GenerationFailedHandler(bool isComplete);
    public static event GenerationFailedHandler OnGenerationFailed;

    [Space]
    [Header("Avatar Settings")]
    [SerializeField] private Animator animator;
    public bool PlayEmotionAnimations = true;

    public enum Emotion
    {
        neutral,
        happy,
        sad,
        angry,
        surprised,
        confused
    }
    string emotionCache;

    private void Start()
    {
        ClearConversation();
        if (textOnly && provider == DialogueProvider.Ollama) StartCoroutine(RefreshModels());
        TextToSpeech.OnAudioPlayback += HandleAudioPlayback;
    }

    private void OnGUI()
    {
        if (!textOnly) return;
        GUILayout.BeginArea(new Rect(12, 12, Mathf.Min(520, Screen.width - 24), Mathf.Min(420, Screen.height - 24)), GUI.skin.box);
        if (provider == DialogueProvider.Ollama)
            DrawOllamaModels();
        else
            GUILayout.Label(provider + " / " + Model);
        if (provider == DialogueProvider.Custom && customAdapter == null && string.IsNullOrWhiteSpace(Model))
            GUILayout.Label("Set Custom Model in the Inspector.");
        input = GUILayout.TextField(input, 1000);
        bool ready = !string.IsNullOrWhiteSpace(Model) || (provider == DialogueProvider.Custom && customAdapter != null);
        GUI.enabled = !pending && !string.IsNullOrWhiteSpace(input) && ready;
        if (GUILayout.Button("Send"))
        {
            GenerateDialogue(input);
            input = "";
        }
        GUI.enabled = true;
        if (GUILayout.Button("Clear")) ClearConversation();
        GUILayout.Label(preview, new GUIStyle(GUI.skin.label) { wordWrap = true, richText = false });
        GUILayout.EndArea();
    }

    private void DrawOllamaModels()
    {
        // Discovery is optional. A student can type a tag even when listing fails.
        GUI.enabled = !pending;
        GUILayout.BeginHorizontal();
        GUILayout.Label("Ollama model");
        ollamaModel = GUILayout.TextField(ollamaModel);
        GUI.enabled = !pending && !refreshing;
        if (GUILayout.Button("Refresh")) StartCoroutine(RefreshModels());
        GUILayout.EndHorizontal();
        GUI.enabled = !pending;
        if (localModels.Count > 0)
        {
            modelScroll = GUILayout.BeginScrollView(modelScroll, GUILayout.Height(90));
            foreach (string name in localModels)
            {
                if (GUILayout.Button(name)) ollamaModel = name;
            }
            GUILayout.EndScrollView();
        }
        else
        {
            GUILayout.Label(modelStatus);
        }
        GUI.enabled = true;
    }

    private IEnumerator RefreshModels()
    {
        refreshing = true;
        modelStatus = "Checking local models...";
        localModels.Clear();
        using var request = UnityWebRequest.Get(DialogueApi.OllamaBase + "/api/tags");
        request.timeout = 5;
        yield return request.SendWebRequest();
        refreshing = false;
        if (request.result != UnityWebRequest.Result.Success)
        {
            modelStatus = "Start Ollama and refresh, or enter a tag manually.";
            yield break;
        }

        try
        {
            localModels = DialogueApi.OllamaModels(request.downloadHandler.text);
            modelStatus = "No models installed. Install a chat model and refresh.";
        }
        catch (JsonException)
        {
            modelStatus = "Cannot read the model list. Enter a tag manually.";
        }
    }

    void OnDestroy()
    {
        TextToSpeech.OnAudioPlayback -= HandleAudioPlayback;
        if (textOnly && pending && !string.IsNullOrEmpty(emotionCache)) StopTalkingAnimation();
    }

    // When a playback is in progress, disable dialogue generation
    private void HandleAudioPlayback(bool isPlaying)
    {
        canGenerateDialogue = !isPlaying;
    }

    // Shared entry point for the microphone and text exercises.
    public void GenerateDialogue(string userMessage)
    {
        if (pending || !canGenerateDialogue) return;
        if (string.IsNullOrWhiteSpace(userMessage))
        {
            RestoreRecording();
            return;
        }

        pending = true;
        preview = "Waiting...";
        StartCoroutine(SendRequest(new Message { role = "user", content = userMessage }));
    }

    private IEnumerator SendRequest(Message user)
    {
        var current = provider;
        bool custom = current == DialogueProvider.Custom;
        var adapter = custom ? customAdapter : null;
        string key = null;
        if (custom && customUseApiKey) key = Environment.GetEnvironmentVariable("CUSTOM_API_KEY")?.Trim();
        if (current == DialogueProvider.OpenAI) key = APIKeys.APIKey;
        if (current == DialogueProvider.Grok) key = APIKeys.GrokKey;

        if (string.IsNullOrWhiteSpace(Model) && adapter == null)
        {
            Fail("Choose a model for " + current);
            yield break;
        }
        if (custom && customUseApiKey && string.IsNullOrEmpty(key))
        {
            Fail("Set CUSTOM_API_KEY");
            yield break;
        }
        if (!custom && current != DialogueProvider.Ollama && string.IsNullOrEmpty(key))
        {
            Fail(current == DialogueProvider.Grok ? "Set XAI_API_KEY" : "Set OPENAI_API_KEY");
            yield break;
        }

        // Commit only complete turns. A retry should never resend a failed utterance.
        var messages = new List<Message>(conversationHistory) { user };
        string payload;
        string endpoint;
        try
        {
            var turns = messages.ToArray();
            int limit = Mathf.Max(1, tokenLimit);
            string model = Model?.Trim() ?? "";
            if (custom)
            {
                endpoint = DialogueApi.CustomEndpoint(customEndpoint, customUseApiKey).AbsoluteUri;
                payload = adapter != null
                    ? adapter.BuildRequest(model, turns, limit)
                    : DialogueApi.BuildCustom(model, turns, limit, customJsonMode);
            }
            else
            {
                endpoint = DialogueApi.Endpoint(current);
                payload = DialogueApi.Build(current, model, turns, limit, jsonSchema);
            }
        }
        catch (Exception error) when (custom || error is JsonException)
        {
            Fail(custom ? "Check custom endpoint and request format" : "Invalid dialogue schema");
            yield break;
        }

        int version = session;
        using (var request = new UnityWebRequest(endpoint, "POST"))
        {
            request.timeout = 120;
            if (string.IsNullOrWhiteSpace(payload))
            {
                Fail("Empty dialogue request");
                yield break;
            }
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(payload));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");

            // Unity can reject HTTP before a request starts in a release build.
            UnityWebRequestAsyncOperation operation;
            try
            {
                if (custom)
                {
                    // Never forward a custom credential to a redirect target.
                    request.redirectLimit = 0;
                    if (customUseApiKey)
                        request.SetRequestHeader(customKeyHeader, customKeyPrefix + key);
                }
                else if (current != DialogueProvider.Ollama)
                    request.SetRequestHeader("Authorization", "Bearer " + key);
                operation = request.SendWebRequest();
            }
            catch (Exception error) when (error is InvalidOperationException || error is ArgumentException)
            {
                Fail(custom ? "Check custom API headers and connection settings" : error.Message);
                yield break;
            }
            yield return operation;
            if (version != session)
            {
                RestoreRecording();
                yield break;
            }
            if (request.result != UnityWebRequest.Result.Success)
            {
                Fail($"{current} HTTP {request.responseCode}: {request.error}");
                yield break;
            }

            ActualResponse reply;
            try
            {
                reply = adapter != null
                    ? adapter.ParseReply(request.downloadHandler.text)
                    : DialogueApi.Parse(current, request.downloadHandler.text);
                if (string.IsNullOrWhiteSpace(reply?.content))
                    throw new JsonException("Empty dialogue reply.");
            }
            catch (Exception error) when (custom || error is JsonException)
            {
                Fail("Invalid or incomplete dialogue reply");
                yield break;
            }

            conversationHistory.Add(user);
            conversationHistory.Add(new Message { role = "assistant", content = reply.content });
            // Keep the system prompt at index zero and trim whole exchanges.
            while ((conversationHistory.Count - 1) / 2 > Mathf.Max(0, conversationLimit))
                conversationHistory.RemoveRange(1, 2);

            string emotion = ParseEmotion(reply.emotion).ToString();
            preview = $"[{emotion}] {reply.content}";
            if (textOnly)
            {
                HandleEmotion(emotion);
                StartTalkingAnimation();
                yield return new WaitForSecondsRealtime(3);
                StopTalkingAnimation();
                pending = false;
                yield break;
            }

            var tts = GetComponent<TextToSpeech>();
            if (tts == null || !tts.isActiveAndEnabled)
            {
                Fail("TTS unavailable");
                yield break;
            }
            pending = false;
            canGenerateDialogue = false;
            tts.CreateSpeech(reply.content, emotion);
        }
    }

    private void Fail(string reason)
    {
        preview = reason;
        Debug.LogError(reason);
        RestoreRecording();
    }

    private void RestoreRecording()
    {
        pending = false;
        OnGenerationFailed?.Invoke(true);
    }

    public void ClearConversation()
    {
        session++;
        preview = "";
        input = "";
        conversationHistory.Clear();
        if (!TryLoadSystemPrompt()) Debug.LogWarning("No character prompt assigned.");
        conversationHistory.Add(new Message
        {
            role = "system",
            content = systemPrompt + "\nReturn only JSON with content (spoken reply) and emotion " +
                "(neutral, happy, sad, angry, surprised, confused)."
        });
    }

    private bool TryLoadSystemPrompt()
    {
        if (systemPromptAsset == null)
        {
            systemPrompt = string.Empty;
            return false;
        }

        systemPrompt = systemPromptAsset.Prompt;
        return !string.IsNullOrWhiteSpace(systemPrompt);
    }

    public void HandleEmotion(string emotion)
    {
        if (!PlayEmotionAnimations)
        {
            emotionCache = Emotion.neutral.ToString();
            return;
        }
        Emotion detectedEmotion = ParseEmotion(emotion);
        emotionCache = detectedEmotion.ToString();
    }

    private Emotion ParseEmotion(string emotion)
    {
        if (Enum.TryParse(emotion, true, out Emotion result) &&
            string.Equals(result.ToString(), emotion, StringComparison.OrdinalIgnoreCase))
        {
            return result;
        }
        return Emotion.neutral;
    }

    public void StartTalkingAnimation()
    {
        if (animator != null) animator.SetBool(emotionCache, true);
    }

    public void StopTalkingAnimation()
    {
        if (animator != null) animator.SetBool(emotionCache, false);
    }
}
