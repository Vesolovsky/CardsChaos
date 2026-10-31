using UnityEngine;
using TMPro;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DissolveBurnShaderToolkit.DemoController
{
public class PrefabSwitcher : MonoBehaviour
{
    [Header("Prefabs")]
    public GameObject[] prefabs;

    [Header("Display")]
    public TMP_Text displayText;
    [TextArea]
    public string[] displayStrings;

    [Header("Parent")]
    public Transform parentObject;

    [Header("Animation")]
    public Animator animationController;

    [Header("Input")]
    public bool enableKeyboardInput = true;

    [Header("Spacebar Event")]
    public string spacebarEvent = "fire";

    private int currentIndex = 0;
    private GameObject currentInstance;

    private void Start()
    {
        

        if (prefabs.Length > 0)
            LoadPrefab(currentIndex);
    }

    private void Update()
    {
        if (!enableKeyboardInput)
            return;

#if ENABLE_INPUT_SYSTEM

        Keyboard keyboard = Keyboard.current;

        if (keyboard == null)
            return;

        if (keyboard.rightArrowKey.wasPressedThisFrame)
            Next();

        if (keyboard.leftArrowKey.wasPressedThisFrame)
            Previous();

        if (keyboard.spaceKey.wasPressedThisFrame)
            TriggerActivePrefabEvent(spacebarEvent);

        if (keyboard.pKey.wasPressedThisFrame)
            TogglePause();

#elif ENABLE_LEGACY_INPUT_MANAGER

        if (Input.GetKeyDown(KeyCode.RightArrow))
            Next();

        if (Input.GetKeyDown(KeyCode.LeftArrow))
            Previous();

        if (Input.GetKeyDown(KeyCode.Space))
            TriggerActivePrefabEvent(spacebarEvent);

        if (Input.GetKeyDown(KeyCode.P))
            TogglePause();

#endif
    }

    private void TogglePause()
    {
        Time.timeScale = (Time.timeScale == 0f) ? 1f : 0f;
    }

    public void SendEvent(string direction)
    {
        direction = direction.ToLower();

        if (direction == "right")
            Next();
        else if (direction == "left")
            Previous();
    }

    public void Next()
    {
        if (prefabs == null || prefabs.Length == 0)
            return;

        currentIndex = (currentIndex + 1) % prefabs.Length;
        LoadPrefab(currentIndex);
    }

    public void Previous()
    {
        if (prefabs == null || prefabs.Length == 0)
            return;

        currentIndex--;

        if (currentIndex < 0)
            currentIndex = prefabs.Length - 1;

        LoadPrefab(currentIndex);
    }

    private void LoadPrefab(int index)
    {
        if (currentInstance != null)
            Destroy(currentInstance);

        currentInstance = Instantiate(prefabs[index], parentObject);
        currentInstance.transform.localPosition = Vector3.zero;
        currentInstance.transform.localRotation = Quaternion.identity;
        currentInstance.transform.localScale = Vector3.one;

        if (displayText != null &&
            displayStrings != null &&
            index < displayStrings.Length)
        {
            displayText.text = displayStrings[index];
        }

        // Fire Activate trigger on Animator
    if (animationController != null)
{
    animationController.SetTrigger("Activate");
}
    }

    public void TriggerActivePrefabEvent(string methodName)
    {
        if (currentInstance == null)
            return;

        currentInstance.SendMessage(
            methodName,
            SendMessageOptions.DontRequireReceiver);
    }
}
}