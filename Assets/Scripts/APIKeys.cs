using System;
using UnityEngine;

// Retain the scene component, but read credentials only from the current process.
public class APIKeys : MonoBehaviour
{
    public static string APIKey => Environment.GetEnvironmentVariable("OPENAI_API_KEY")?.Trim();
    public static string GrokKey => Environment.GetEnvironmentVariable("XAI_API_KEY")?.Trim();
}
