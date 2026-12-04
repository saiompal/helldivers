using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

[InitializeOnLoad]
public static class CameraHelpChecks
{
    private const string Running = "CameraHelpChecks.Running";
    private static int stage;
    private static double started, since;
    private static string failure;
    private static GameplayHelp help;
    private static MapFlipController flip;
    private static Rigidbody2D body;
    private static CameraFollow follow;
    private static Keyboard keyboard;
    private static float pausedTime, pausedCycle;
    private static Vector3 pausedPlayer, pausedCamera;
    private static Quaternion pausedMap;
    private static InputSettings.BackgroundBehavior oldBackground;
    private static InputSettings.EditorInputBehaviorInPlayMode oldEditorInput;
    private static readonly List<string> report = new List<string>();

    static CameraHelpChecks()
    {
        EditorApplication.update += Tick;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (SessionState.GetBool(Running, false) && (type == LogType.Error || type == LogType.Exception)) failure = message;
        };
    }
    public static void Run()
    {
        Require(Environment.GetCommandLineArgs().Contains("-uiReviewSmoke"), "Pass -uiReviewSmoke to isolate saves and analytics.");
        Directory.CreateDirectory("UIReview/CameraHelp");
        stage = -1; failure = null; report.Clear(); started = since = EditorApplication.timeSinceStartup;
        EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        SessionState.SetBool(Running, true); EditorApplication.EnterPlaymode();
    }
    private static void Require(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }
    private static object Invoke(object obj, string method, params object[] args) => obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args);
    private static void Set(object obj, string name, object value) => obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(obj, value);
    private static void Next() { stage++; since = EditorApplication.timeSinceStartup; }
    private static void Click(Button button) => ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
    private static void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
    private static void Snapshot()
    {
        pausedTime = Time.time; pausedPlayer = body.transform.position; pausedCamera = Camera.main.transform.position;
        pausedCycle = flip.CycleProgress01; pausedMap = flip.MapRoot.rotation;
    }
    private static void VerifyFrozen()
    {
        Require(help.IsOpen && Time.timeScale == 0 && !GameManager.Instance.CanPlayerMove, "Help did not pause gameplay.");
        Require(Mathf.Abs(Time.time - pausedTime) < .001f, "Scaled gameplay clock advanced while reading help.");
        Require(Vector3.Distance(body.transform.position, pausedPlayer) < .001f, "Player moved while help was open.");
        Require(Vector3.Distance(Camera.main.transform.position, pausedCamera) < .001f, "Camera moved while help was open.");
        Require(Mathf.Abs(flip.CycleProgress01 - pausedCycle) < .001f && Quaternion.Angle(flip.MapRoot.rotation, pausedMap) < .001f,
            "Map or flip countdown advanced while help was open.");
    }
    private static Button HelpButton() => help.transform.Find(GameplayHudRuntime.RootName + "/How to Play").GetComponent<Button>();
    private static Button ModalButton(string name) => help.transform.Find("Gameplay Controls Overlay/Controls Panel/" + name).GetComponent<Button>();
    private static void Pose(Vector2 center, float angle = 0)
    {
        var rotation = Quaternion.Euler(0, 0, angle);
        Vector3 offset = Vector3.Scale(body.GetComponent<Collider2D>().offset, body.transform.lossyScale);
        Vector3 position = (Vector3)center - rotation * offset;
        body.transform.SetPositionAndRotation(position, rotation); body.position = position; body.rotation = angle;
    }
    private static Vector2 Actor() => body.transform.TransformPoint(body.GetComponent<Collider2D>().offset);
    private static void Frame(float delta = 1f / 60f)
    {
        Invoke(follow, "Tick", delta);
        Vector3 p = Camera.main.transform.position;
        Require(!float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsInfinity(p.x) && !float.IsInfinity(p.y), "Camera state is not finite.");
    }
    private static void MotionChecks()
    {
        follow.enabled = false; body.GetComponent<PlayerMovement>().enabled = false;
        body.simulated = false; body.interpolation = RigidbodyInterpolation2D.None;
        Set(follow, "blend", 1f); Set(follow, "targetBlend", 1f); Set(follow, "currentFollowSize", 4f); Set(follow, "targetFollowSize", 4f);
        Camera.main.orthographicSize = 4;
        Pose(Vector2.zero); follow.SnapToPlayer();
        Vector3 origin = Camera.main.transform.position;
        for (int i = 0; i < 360; i++) { Pose(Vector2.zero, i); Frame(); }
        Require(Vector3.Distance(origin, Camera.main.transform.position) < .002f, "Rolling collider offset makes the camera wobble.");
        for (int i = 0; i < 360; i++) { Pose(new Vector2(Mathf.Sin(i * .17f) * .15f, Mathf.Cos(i * .13f) * .12f), i); Frame(); }
        Require(Vector3.Distance(origin, Camera.main.transform.position) < .002f, "Camera follows sub-dead-zone vibration.");
        report.Add("PASS: stationary collider centre during 360-degree body rotation and 360 frames of small vibration leaves the view steady.");
        Pose(Vector2.zero); follow.SnapToPlayer();
        Vector3 previous = Camera.main.transform.position; float maxStep = 0;
        for (int i = 1; i <= 240; i++)
        {
            Pose(new Vector2(i * 7.5f / 60f, 0)); Frame();
            Vector3 now = Camera.main.transform.position;
            Require(now.x >= previous.x - .001f, "Rightward movement causes reverse camera recentering.");
            maxStep = Mathf.Max(maxStep, Vector3.Distance(previous, now)); previous = now;
        }
        Require(maxStep < .2f, "Horizontal follow snaps: max frame movement " + maxStep);
        report.Add("PASS: four-second run remains monotonic across map boundaries; maximum frame displacement=" + maxStep.ToString("F4") + " units.");
        Pose(Vector2.zero); follow.SnapToPlayer(); previous = Camera.main.transform.position;
        for (int i = 0; i < 160; i++)
        {
            float t = i / 60f;
            Pose(new Vector2(0, Mathf.Max(0, 15 * t - .5f * 29.43f * t * t))); Frame();
            Vector3 screen = Camera.main.WorldToViewportPoint(Actor());
            Require(screen.y > .075f && screen.y < .92f, "Jump leaves the player outside the viewing area: " + screen);
            Require(Vector3.Distance(previous, Camera.main.transform.position) < .32f, "Jump tracking snaps.");
            previous = Camera.main.transform.position;
        }
        Pose(new Vector2(0, 10)); follow.SnapToPlayer(); previous = Camera.main.transform.position;
        for (int i = 0; i < 100; i++)
        {
            Pose(new Vector2(0, Mathf.Max(-18, 10 - i * 22f / 60f))); Frame();
            Vector3 screen = Camera.main.WorldToViewportPoint(Actor());
            Require(screen.y > .075f && screen.y < .92f, "Fast fall loses the player: " + screen);
            Require(Vector3.Distance(previous, Camera.main.transform.position) < .5f, "Fast fall tracking snaps.");
            previous = Camera.main.transform.position;
        }
        report.Add("PASS: jump, landing and maximum-speed fall stay visible without abrupt camera steps.");
        Pose(new Vector2(-21.5f, -10.65f)); follow.SnapToPlayer();
        Vector3 anchor = Camera.main.WorldToViewportPoint(Actor());
        Invoke(flip, "BeginTurn");
        for (int i = 0; i <= 120; i++)
        {
            Invoke(flip, "ApplyTurn", i / 120f); Frame(1f / 120f);
            Vector3 screen = Camera.main.WorldToViewportPoint(Actor());
            Require(Vector2.Distance(anchor, screen) < .002f, "Player's screen position moves during a map turn.");
        }
        previous = Camera.main.transform.position; flip.Stop(); body.simulated = false; Frame();
        Require(Vector3.Distance(previous, Camera.main.transform.position) < .03f, "Camera snaps after the map turn.");
        Invoke(flip, "BeginTurn"); flip.Stop(); body.simulated = false;
        Pose(new Vector2(-21.5f, -10.65f)); follow.SnapToPlayer();
        for (int i = 0; i < 120; i++) Frame(0);
        Frame();
        report.Add("PASS: 120-step flip holds player screen position; flip finish and zero-delta pause/resume remain finite and steady.");
        follow.enabled = true; body.GetComponent<PlayerMovement>().enabled = true;
        body.interpolation = RigidbodyInterpolation2D.Interpolate; body.simulated = true;
    }
    private static void Tick()
    {
        if (!SessionState.GetBool(Running, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        try
        {
            double now = EditorApplication.timeSinceStartup;
            Require(now - started < 150, "Camera/help checks timed out at " + stage);
            if (failure != null) throw new Exception(failure);
            if (now - since < .15) return;
            var game = GameManager.Instance;
            switch (stage)
            {
                case -1:
                    SceneManager.LoadScene(LevelCatalog.GetSceneName(5)); Next(); break;
                case 0:
                    if (game == null) return;
                    help = Object.FindAnyObjectByType<GameplayHelp>();
                    Require(help != null && game.IsPreviewing, "Help is missing during preview.");
                    body = Object.FindAnyObjectByType<PlayerMovement>().GetComponent<Rigidbody2D>();
                    follow = Camera.main.GetComponent<CameraFollow>(); flip = Object.FindAnyObjectByType<MapFlipController>();
                    Require(help.transform.Find("Gameplay Controls Overlay/Controls Panel/Q Key") != null, "Gameplay controls omit Q.");
                    Click(HelpButton()); Snapshot(); Next(); break;
                case 1:
                    if (now - since < .6) return;
                    VerifyFrozen();
                    ReferenceUiReview.Capture("CameraHelp/preview-paused", 1280, 720);
                    Click(ModalButton("Resume"));
                    Require(!help.IsOpen && Time.timeScale == 1, "Resume button did not restore time.");
                    report.Add("PASS: preview pauses for help and Resume restores the countdown.");
                    Next(); break;
                case 2:
                    if (!game.CanPlayerMove || now - since < 7) return;
                    flip.Stop(); MotionChecks(); flip.Begin();
                    ReferenceUiReview.Capture("CameraHelp/hud", 1280, 720);
                    oldBackground = InputSystem.settings.backgroundBehavior; oldEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
                    InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                    InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                    keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
                    Set(game, "chargesRemaining", 2); Invoke(game, "UpdateChargesText");
                    Click(HelpButton()); Snapshot(); Keys(Key.R, Key.F, Key.Q, Key.Space);
                    game.RequestReveal(); body.GetComponent<ShadowCloneSpawner>().RequestShadow();
                    Next(); break;
                case 3:
                    if (now - since < .6) return;
                    VerifyFrozen(); Require(game.ChargesRemaining == 2 && game.gameObject.scene.name == LevelCatalog.GetSceneName(5), "Paused input used a charge or restarted the scene.");
                    Require(body.GetComponent<ShadowCloneSpawner>().CurrentShadow == null, "Q created a shadow while help was open.");
                    ReferenceUiReview.Capture("CameraHelp/gameplay-paused", 1280, 720);
                    Keys(); Next(); break;
                case 4:
                    Keys(Key.Escape); Next(); break;
                case 5:
                    Require(!help.IsOpen && Time.timeScale == 1 && SceneManager.GetActiveScene().name == LevelCatalog.GetSceneName(5), "Escape quit the level instead of closing controls.");
                    Keys(); report.Add("PASS: gameplay clock, physics, camera and countdown freeze; R/F/Q/Space are blocked; Escape resumes without quitting.");
                    Set(flip, "turnSeconds", 2f); Invoke(flip, "BeginTurn"); Next(); break;
                case 6:
                    if (now - since < .3) return;
                    Require(flip.IsTurning, "Turn completed before pause fixture.");
                    Click(HelpButton()); Snapshot(); Next(); break;
                case 7:
                    if (now - since < .6) return;
                    VerifyFrozen(); Click(ModalButton("Close"));
                    report.Add("PASS: opening help mid-flip freezes the turn and X resumes it.");
                    help.Open(); SceneManager.LoadScene("MainMenu"); Next(); break;
                case 8:
                    Require(Time.timeScale == 1, "Unloading paused help left the next scene frozen.");
                    var menu = Object.FindAnyObjectByType<MainMenu>();
                    Require(menu != null && menu.transform.Find("Background/BackdropArt") != null, "Original menu artwork was lost.");
                    report.Add("PASS: scene unload restores time and preserves the original menu artwork."); Finish(null); break;
            }
        }
        catch (Exception exception) { Finish(exception.ToString()); }
    }
    private static void Finish(string error)
    {
        SessionState.SetBool(Running, false);
        if (keyboard != null)
        {
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = oldBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = oldEditorInput;
        }
        Time.timeScale = 1;
        File.WriteAllLines("UIReview/CameraHelp/checks.txt", report.Concat(new[] { error ?? "CAMERA_HELP_CHECKS_SUCCESS" }));
        if (error != null) Debug.LogError(error); else Debug.Log("CAMERA_HELP_CHECKS_SUCCESS");
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
