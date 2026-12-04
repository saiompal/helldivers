using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

[DefaultExecutionOrder(200)]
public sealed class GameplayHelp : MonoBehaviour
{
    public bool IsOpen { get; private set; }
    public bool BlocksGameplayInput => IsOpen || Time.frameCount == closedFrame;

    private GameManager owner;
    private Canvas canvas;
    private RectTransform stars, overlay, panel;
    private Button helpButton, resumeButton;
    private TMP_Text question;
    private float previousTimeScale;
    private bool ownsPause;
    private int closedFrame = -1;

    public static GameplayHelp Ensure(GameManager manager, Canvas rootCanvas, RectTransform starPanel)
    {
        // Keep modal controls above world sprites, including camera-rendered UI.
        rootCanvas.sortingOrder = Mathf.Max(100, rootCanvas.sortingOrder);
        if (EventSystem.current == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        if (rootCanvas.GetComponent<GraphicRaycaster>() == null) rootCanvas.gameObject.AddComponent<GraphicRaycaster>();
        var help = rootCanvas.GetComponent<GameplayHelp>() ?? rootCanvas.gameObject.AddComponent<GameplayHelp>();
        help.owner = manager; help.canvas = rootCanvas; help.stars = starPanel;
        if (help.helpButton == null) help.Build();
        help.Layout();
        return help;
    }

    private void Build()
    {
        helpButton = GameUi.Button("How to Play", stars.parent, "?", Vector2.zero, new Vector2(64, 64), false, false);
        helpButton.GetComponent<UiShapeGraphic>().Configure(UiShapeGraphic.Shape.Circle,
            new Color(.032f, .042f, .058f), GameplayHudRuntime.LightBlue, 2);
        question = helpButton.transform.Find("Label").GetComponent<TMP_Text>();
        question.color = GameplayHudRuntime.LightBlue;
        helpButton.onClick.AddListener(Open);

        overlay = GameUi.Rect("Gameplay Controls Overlay", canvas.transform, Vector2.zero, Vector2.zero);
        GameUi.Stretch(overlay);
        var dim = GameUi.Shape("Dimmer", overlay, UiShapeGraphic.Shape.Rounded, Vector2.zero,
            Vector2.zero, new Color(0, 0, 0, .78f), Color.clear, 0, 0);
        GameUi.Stretch(dim.rectTransform); dim.raycastTarget = true;
        var background = GameUi.Shape("Controls Panel", overlay, UiShapeGraphic.Shape.Rounded, Vector2.zero,
            new Vector2(680, 720), new Color(.025f, .035f, .055f), GameplayHudRuntime.LightBlue, 2.5f, 24);
        background.raycastTarget = true; panel = background.rectTransform;
        GameUi.Text("Heading", panel, "How to Play", 38, new Vector2(0, 296), new Vector2(560, 64));
        GameUi.Text("Pause Status", panel, "GAME PAUSED", 18, new Vector2(0, 244), new Vector2(540, 36), GameplayHudRuntime.LightBlue);
        GameUi.Divider(panel, 208, 570);
        var close = GameUi.Button("Close", panel, "X", new Vector2(294, 306), new Vector2(48, 48), false, false);
        close.transform.Find("Label").GetComponent<TMP_Text>().fontSize = 24;
        close.onClick.AddListener(Close);
        ControlsHelpContent.BuildRows(panel, 140, 75, DeviceVisibility.IsMobileDevice);
        resumeButton = GameUi.Button("Resume", panel, "Resume Game", new Vector2(0, -266), new Vector2(360, 64), false, false);
        resumeButton.GetComponent<UiShapeGraphic>().Configure(UiShapeGraphic.Shape.Rounded,
            new Color(.04f, .12f, .16f), GameplayHudRuntime.LightBlue, 2, 12);
        resumeButton.transform.Find("Label").GetComponent<TMP_Text>().fontSize = 28;
        resumeButton.onClick.AddListener(Close);
        GameUi.Text("Close Hint", panel, DeviceVisibility.IsMobileDevice ? "Resume when you're ready" : "ESC to resume", 20,
            new Vector2(0, -326), new Vector2(560, 32), new Color(.65f, .74f, .8f));
        overlay.gameObject.SetActive(false);
    }

    public void Open()
    {
        if (IsOpen || owner == null || owner.IsFinished) return;
        previousTimeScale = Time.timeScale;
        ownsPause = true; IsOpen = true; Time.timeScale = 0f;
        overlay.SetAsLastSibling(); overlay.gameObject.SetActive(true);
        helpButton.interactable = false;
        Layout();
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(resumeButton.gameObject);
    }

    public void Close()
    {
        if (!IsOpen && !ownsPause) return;
        IsOpen = false; closedFrame = Time.frameCount;
        if (overlay != null) overlay.gameObject.SetActive(false);
        if (ownsPause) { Time.timeScale = previousTimeScale; ownsPause = false; }
        if (helpButton != null) helpButton.interactable = owner != null && !owner.IsFinished;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void Update()
    {
        if (owner == null) { Close(); return; }
        if (IsOpen && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Close();
        if (owner.IsFinished && IsOpen) Close();
        helpButton.gameObject.SetActive(!owner.IsFinished);
        helpButton.interactable = !IsOpen && !owner.IsFinished;
        Layout();
    }

    private void Layout()
    {
        if (canvas == null || stars == null || helpButton == null) return;
        float scale = Mathf.Max(canvas.scaleFactor, .001f);
        Rect safe = Screen.safeArea;
        bool mobile = DeviceVisibility.IsMobileDevice;
        float touchPixels = mobile ? Mathf.Clamp(Mathf.Min(Screen.width, Screen.height) * .12f, 44, 88) : 44;
        float buttonSize = Mathf.Max(64, touchPixels / scale);
        var rect = (RectTransform)helpButton.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1);
        rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = Vector2.one * buttonSize;
        rect.anchoredPosition = new Vector2(stars.anchoredPosition.x + stars.sizeDelta.x * .5f + 16 + buttonSize * .5f,
            Mathf.Min(stars.anchoredPosition.y, -(Screen.height - safe.yMax + 8) / scale - buttonSize * .5f));
        question.rectTransform.sizeDelta = rect.sizeDelta;
        question.fontSize = buttonSize * .6f;
        float margin = mobile ? Mathf.Min(Screen.width, Screen.height) * .04f : 16;
        float availableScale = Mathf.Min((safe.width - 2 * margin) / 680, (safe.height - 2 * margin) / 720);
        float pixelsPerUnit = mobile ? availableScale : Mathf.Min(scale, availableScale);
        panel.localScale = Vector3.one * Mathf.Max(.1f, pixelsPerUnit) / scale;
        panel.anchoredPosition = (safe.center - new Vector2(Screen.width, Screen.height) * .5f) / scale;
    }

    private void OnDisable() => Close();
    private void OnDestroy() => Close();
}
