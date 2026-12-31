# Virtual Session With Multilingual Virtual Agent
This is a virtual icebreaker session with a multilingual conversational virtual agent aimed to reduce foreign language anxiety for non-native speakers by allowing them to speak casually using their mother tongue while listening the virtual agent's speech in the target language (English by default).

Talk to the agent like **using a walkie-talkie** - press and hold the talk button (A button on the Oculus right controller by default) to speak, release when you want to finish.

There are two scenes for VR and non-vr respectively. This can be chosen from the scene folder

# Setup instructions
Most of the scripts that require setting up were attached to the AIManager object in the scene. Additionally, the gaze model was attached to the avatar's root and the lip-sync was attached to its head.

## Classroom quick start

Open the project with Unity 6000.3.10f1. On Windows, use a short checkout path such as `C:\Unity\Agent` because some texture metadata paths are long.

Open `Assets/Scene/NonVRScene.unity` and select **AIManager → LLM Dialogue Manager**. Choose a **Provider** before entering Play mode. Each provider has its own model field.

| Provider | Model field | Setup |
| --- | --- | --- |
| OpenAI (default) | Chosen Model | Set `OPENAI_API_KEY`. The scenes use `gpt-4o`. |
| Grok | Grok Model | Set `XAI_API_KEY`. The default is `grok-4.7`. Choose a model available to your account that supports [structured outputs](https://docs.grok.com/developers/model-capabilities/text/structured-outputs). |
| Ollama | Ollama Model | Start Ollama. Choose any installed chat model that supports structured JSON. In voice mode, enter its exact tag from `ollama list` before pressing Play. The [local API](https://docs.ollama.com/api/chat) runs on `127.0.0.1:11434`. |

Set keys in the environment of the Unity Editor process. Restart the editor after changing them. If launching through Hub, quit Hub first so the new process inherits the variables. Remove any old key from `Assets/Scripts/APIKeys.cs`. If you previously followed the old setup, run `git update-index --no-assume-unchanged Assets/Scripts/APIKeys.cs` before updating your checkout.

### Text exercise

1. Enable **Text Only** and **Play Emotion Animations**. Press Play. Ollama in this mode requires no API keys, microphone or cloud speech services.
2. With Ollama, select a local model in the Game view or type its tag. **Refresh** reloads the list after installation. You can also prefill the model field in the Inspector. Switching models keeps the conversation until you press **Clear**.
3. Type “I just won the competition!” in the Game view and press **Send**. Compare the reply and emotion with Kevin's animation. Each preview lasts three seconds.
4. Try “I lost my wallet” and compare the result. **Clear** resets the conversation. The model picks one of six existing Animator states. Try changing the system prompt to explore how context affects that choice.

Ollama uses local HTTP. The project allows HTTP in the Editor and development builds. Use a development build for local Ollama testing. A standalone headset would need its own service at the loopback address.

### Voice exercise

Disable **Text Only** before pressing Play. Both scenes use OpenAI for transcription and speech synthesis, so voice mode requires `OPENAI_API_KEY` even with Grok or Ollama dialogue. Grok voice mode requires both keys. For a shared classroom deployment, keep provider credentials on a server you control.

## Connect your own dialogue API

Select **Custom** in AIManager → LLM Dialogue Manager. Set **Custom Endpoint** to the full POST URL, including the route. Use HTTPS for remote services. For a local exercise, unauthenticated HTTP on loopback works in the Editor and development builds. Use the final URL directly because the client does not follow redirects.

- For a Chat Completions-compatible server, set **Custom Model** and leave **Custom Adapter** empty. The request includes `model`, `messages`, `max_tokens` and `stream: false`. Enable **Custom Json Mode** only if the server supports `response_format: {"type":"json_object"}`. The server should return JSON text in `choices[0].message.content`, for example `{"choices":[{"message":{"content":"{\"content\":\"Hello!\",\"emotion\":\"happy\"}"}}]}`.
- If the server requires authentication, enable **Custom Use Api Key** and set `CUSTOM_API_KEY` in the Unity process environment. The default header is `Authorization` with the prefix `Bearer ` (including the space). For a raw API key, set **Custom Key Header** to `X-API-Key` and clear **Custom Key Prefix**. Keep credentials out of scene files and URLs.

### Use your own JSON fields

Save the example as `Assets/Scripts/StudentDialogueAdapter.cs`, add it to AIManager, and drag the component into **Custom Adapter**. This example sends `history` and `limit` and expects `{"say":"Hello!","mood":"happy"}`. It can leave **Custom Model** blank. Adapt the two methods to your server. The manager handles JSON POST, authentication, history and animation.

```csharp
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public class StudentDialogueAdapter : CustomDialogueAdapter
{
    public override string BuildRequest(string model, Message[] messages, int tokenLimit)
    {
        // Send the full context, including the system prompt and the current user turn.
        return JsonConvert.SerializeObject(new { history = messages, limit = tokenLimit });
    }

    public override ActualResponse ParseReply(string responseBody)
    {
        // Translate the server's field names into the avatar's vocabulary.
        var data = JObject.Parse(responseBody);
        return new ActualResponse
        {
            content = (string)data["say"],
            emotion = (string)data["mood"]
        };
    }
}
```

Try **Text Only** first. For voice mode, the OpenAI speech requirements above still apply.

## Setting up the Transcribe service
First, locate the Transcribe component on the AIManager; there are various settings that might be worth playing with. The Model field shows the name of the model called for the transcription task. 'gpt-4o-transcribe' is fine. The trim settings control how slience were trimed from the recording.

### Choosing up the mic
In the *preferred device* list, type in a series of device names in order to compare with exsisting device list. All the names should be in **UPPER CASE**.

Alternatively, you can run the project once and search for "Mic" in the console to check the logged device name list.

### Choosing language & translation
Select a language in the *Language Mode* section to set a preferred transcription language. In a multilanguage FLA training scenario, this should match the language that the participant use during the session.
* Note that this does not strictly limit the resulting language; it only sets a bias to language recognition.
If the model confidently detects a different language, it will still output in that specific language. In practice, closely related languages like Portuguese and Spanish may be confused with wrong language mode, but drastically different languages like Chinese and German will not be much affected.

More language can be added through script, check the annotation for more information.

The *Translation* option determines whether the model will attempt to translate everything to English or transcribe with the detected language.

## Setting up the Dialogue Manager
The LLM Dialogue Manager component holds most of the options for the conversation with the LLM.

Conversation Limit counts completed user/assistant pairs. Token Limit caps generated tokens. If a reasoning model returns an incomplete reply, increase the limit and retry.

### System prompt & structured reply
The system prompt defines the default settings and knowledge of the LLM instance; it may contain information such as personalities, tasks, environment context, and even the agent's native language.
* The **default reply language** of the agent is defined in the system prompt.

To customise the system prompt, go to Create -> AI -> System Prompt Asset to create a new system promt asset, type in the prompt in the editor and assign it to the *System Prompt Asset*.

The dialogue schema requires `content` and `emotion`. Keep those fields when editing the schema. Supported emotions are `neutral`, `happy`, `sad`, `angry`, `surprised` and `confused`. Unknown labels fall back to neutral.

## Setting up the Text To Speech service
The *Selected Voice* parameter allows selecting a voice for the agent. This is useful when changing the avatar appearance for the agent, [https://platform.openai.com/docs/guides/text-to-speech#voice-options](here) to find the complete voice list and samples.

## Other settings and notes
* The emotion animations for the avatar were downloaded from Mixamo, and many of them were meant for more cartoon-style characters. During the pilot study, many participants complained that the animations were over-exaggerated. This can be switched off with the *Play Emotion Animation* option in the LLMDialogueManager; switching it off will result in the agent always speaking with the natural animation.
* The gaze and head model is not made for making quick turns; it's advised to limit the participants' movement range.
* The talk button for VR was bound using the *\[BuildingBlock\] Controller Buttons Mapper*, more controls can be added in the same way.
* The talk button for non-VR is space by default.
* It's common to experience a lag or slight freeze during the first transcription task of each session. This is due to Mic warming up.

## Research paper
My research paper can be found here: [https://dl.acm.org/doi/10.1145/3717511.3749308]
