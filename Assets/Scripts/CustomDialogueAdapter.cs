using UnityEngine;

// Attach a subclass to AIManager when the server uses its own JSON contract.
// The manager handles transport, authentication, history and animation.
public abstract class CustomDialogueAdapter : MonoBehaviour
{
    public abstract string BuildRequest(string model, Message[] messages, int tokenLimit);
    public abstract ActualResponse ParseReply(string responseBody);
}
