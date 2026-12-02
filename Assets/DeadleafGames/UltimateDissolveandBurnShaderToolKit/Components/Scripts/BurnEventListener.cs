using UnityEngine;

namespace DissolveBurnShaderToolkit.Controller
{
public class BurnEventListener : MonoBehaviour
{
    public BurnController burnController;

    [Header("Filter")]
    [Tooltip("Only react to this burn message")]
    public string listenForMessage = "BurnFinished";

    private void OnEnable()
    {
        if (burnController != null)
        {
            burnController.OnBurnFinished += HandleBurnFinished;
        }
    }

    private void OnDisable()
    {
        if (burnController != null)
        {
            burnController.OnBurnFinished -= HandleBurnFinished;
        }
    }

    private void HandleBurnFinished(string message)
    {
        Debug.Log("Burn event received: " + message);

        if (message != listenForMessage)
            return;

        Debug.Log($"Matched message: {listenForMessage}");

        // Do your logic here
    }
}
}