using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public enum DialogueProvider { OpenAI, Grok, Ollama }

[Serializable]
public class Message
{
    public string role;
    public string content;
}

public class ActualResponse
{
    public string content;
    public string emotion;
}

// Keep provider-specific envelopes independent of the Unity scene and audio lifecycle.
public static class DialogueApi
{
    public const string OllamaBase = "http://127.0.0.1:11434";

    public static List<string> OllamaModels(string body)
    {
        // Preserve the exact tags, including custom model names and namespaces.
        if (!(JObject.Parse(body)["models"] is JArray models))
            throw new JsonException("Missing Ollama model list.");

        var names = new List<string>();
        foreach (var item in models)
        {
            var name = (item as JObject)?["name"];
            if (name?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)name))
                names.Add((string)name);
        }
        return names;
    }

    public static string Endpoint(DialogueProvider provider)
    {
        switch (provider)
        {
            case DialogueProvider.Grok: return "https://api.x.ai/v1/responses";
            case DialogueProvider.Ollama: return OllamaBase + "/api/chat";
            default: return "https://api.openai.com/v1/chat/completions";
        }
    }

    public static string Build(DialogueProvider provider, string model, Message[] messages,
        int limit, string jsonSchema)
    {
        var wrapper = JObject.Parse(jsonSchema);
        var schema = wrapper["schema"] as JObject;
        if (schema == null || string.IsNullOrWhiteSpace((string)wrapper["name"]))
            throw new JsonException("Expected a named dialogue schema.");

        switch (provider)
        {
            case DialogueProvider.Ollama:
                return JsonConvert.SerializeObject(new
                {
                    model, messages, stream = false, think = false, format = schema,
                    options = new { num_predict = limit }
                });
            case DialogueProvider.Grok:
                wrapper["type"] = "json_schema";
                return JsonConvert.SerializeObject(new
                {
                    model, input = messages, store = false, max_output_tokens = limit,
                    text = new { format = wrapper }
                });
            default:
                return JsonConvert.SerializeObject(new
                {
                    model, messages, max_completion_tokens = limit,
                    response_format = new { type = "json_schema", json_schema = wrapper }
                });
        }
    }

    public static ActualResponse Parse(DialogueProvider provider, string body)
    {
        var response = JObject.Parse(body);
        JToken reply = null;
        switch (provider)
        {
            case DialogueProvider.Ollama:
                if ((string)response["done_reason"] != "length")
                    reply = response.SelectToken("message.content");
                break;
            case DialogueProvider.Grok:
                // Reasoning items can precede the assistant message.
                if ((string)response["status"] == "completed")
                    reply = response.SelectToken("output[?(@.type == 'message')].content[?(@.type == 'output_text')].text");
                break;
            default:
                if ((string)response.SelectToken("choices[0].finish_reason") != "length")
                    reply = response.SelectToken("choices[0].message.content");
                break;
        }

        if (reply?.Type != JTokenType.String)
            throw new JsonException("Missing or incomplete reply.");
        var data = JObject.Parse((string)reply);
        if (data["content"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)data["content"]))
            throw new JsonException("Expected spoken text.");

        return new ActualResponse
        {
            content = ((string)data["content"]).Trim(),
            emotion = data["emotion"]?.Type == JTokenType.String ? (string)data["emotion"] : "neutral"
        };
    }
}
