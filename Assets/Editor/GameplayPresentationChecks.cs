using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Run with -batchmode -executeMethod GameplayPresentationChecks.Run -uiReviewSmoke.
// Uses actual scene lifecycles and physics triggers, with isolated saves/analytics.
[InitializeOnLoad]
public static class GameplayPresentationChecks
{
    private const string Running = "GameplayPresentationChecks.Running";
    private static int level = -1, stage;
    private static double since, started;
    private static string failure;
    private static Rigidbody2D player;
    private static PortalController departure, arrival;
    private static Vector3 portalBefore;

    static GameplayPresentationChecks()
    {
        EditorApplication.update += Tick;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (SessionState.GetBool(Running, false) && (type == LogType.Error || type == LogType.Exception))
                failure = message;
        };
    }

    public static void Run()
    {
        Require(Environment.GetCommandLineArgs().Contains("-uiReviewSmoke"), "Pass -uiReviewSmoke to isolate saves and analytics.");
        Directory.CreateDirectory("UIReview");
        File.WriteAllText("UIReview/gameplay-presentation.txt", "");
        level = -1; stage = 0; started = since = EditorApplication.timeSinceStartup; failure = null;
        EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        SessionState.SetBool(Running, true);
        EditorApplication.EnterPlaymode();
    }

    public static void ReviewMenuArtwork()
    {
        Require(Environment.GetCommandLineArgs().Contains("-uiReviewSmoke"), "Pass -uiReviewSmoke to isolate saves and analytics.");
        Directory.CreateDirectory("UIReview");
        EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        var menu = Object.FindAnyObjectByType<MainMenu>();
        Invoke(menu, "Bind");
        menu.ShowHome();
        VerifyMenuArtwork(menu);
        ReferenceUiReview.Capture("restored-menu-home", 1280, 720);
        menu.ShowHelp();
        Require(menu.transform.Find(MainMenu.LayoutName + "/Home/How To Play/Q Key") != null, "Help is missing Q.");
        ReferenceUiReview.Capture("restored-menu-help", 1280, 720);
        menu.ShowLevelMap();
        VerifyMenuArtwork(menu);
        ReferenceUiReview.Capture("restored-menu-map", 1280, 720);
        File.WriteAllText("UIReview/menu-artwork-checks.txt", "PASS: original backdrop image is active on home, help and map; Q instruction retained.\n");
        Debug.Log("MENU_ARTWORK_CHECKS_SUCCESS");
    }

    private static void VerifyMenuArtwork(MainMenu menu)
    {
        var backdrop = menu.transform.Find("Background/BackdropArt");
        Require(backdrop != null && backdrop.gameObject.activeInHierarchy, "Original menu backdrop is missing or inactive.");
        var image = backdrop.GetComponent<Image>();
        Require(image != null && image.enabled && image.sprite != null && image.color.a > .99f,
            "Original menu artwork is not visible.");
        Require(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(image.sprite)) == "3c2a14258f95f4b4abefa7bc9d533adc",
            "Menu is not using its original artwork.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Invoke(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    private static void Next() { stage++; since = EditorApplication.timeSinceStartup; }
    private static void Place(Vector3 position)
    {
        player.position = position; player.transform.position = position;
        player.linearVelocity = Vector2.zero;
        Physics2D.SyncTransforms();
    }
    private static void VerifyVisual()
    {
        var visual = player.GetComponentInChildren<CharacterVisual>();
        Require(visual != null, "Missing character visual in " + SceneManager.GetActiveScene().name);
        visual.AlignToBody();
        var art = visual.GetComponent<SpriteRenderer>();
        Require(art.enabled && art.sprite != null && art.sortingOrder > 5, "Player artwork is hidden behind geometry.");
        Require(Quaternion.Angle(visual.transform.rotation, Quaternion.identity) < .01f, "Character is not upright.");
        var collider = player.GetComponent<Collider2D>();
        Require(!player.simulated || Mathf.Abs(visual.transform.position.y - collider.bounds.min.y) < .02f,
            "Shoe pivot is not on collider bottom: " + visual.transform.position + " versus " + collider.bounds);
        Require(Mathf.Abs(visual.transform.lossyScale.x - visual.transform.lossyScale.y) < .001f,
            "Character artwork is stretched.");
        // Every idle/walk frame must use its authored shoe pivot rather than the texture center.
        var data = new SerializedObject(player.GetComponent<PlayerMovement>());
        var idle = (Sprite)data.FindProperty("idleSprite").objectReferenceValue;
        Require(idle.pivot.y / idle.rect.height < .1f, "Idle shoes are not the pivot.");
        var frames = data.FindProperty("walkFrames");
        for (int i = 0; i < frames.arraySize; i++)
        {
            art.sprite = (Sprite)frames.GetArrayElementAtIndex(i).objectReferenceValue;
            visual.AlignToBody();
            Require(art.sprite.pivot.y / art.sprite.rect.height < .1f, "Walking shoes are not the pivot.");
            Require(!player.simulated || Mathf.Abs(visual.transform.position.y - collider.bounds.min.y) < .02f, "Walk frame lifts off the ground.");
        }
        art.sprite = idle;
    }
    private static void Tick()
    {
        if (!SessionState.GetBool(Running, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        try
        {
            double now = EditorApplication.timeSinceStartup;
            Require(now - started < 220, "Gameplay checks timed out at level " + level + " stage " + stage);
            if (failure != null) throw new Exception(failure);
            if (now - since < .25) return;
            if (level == -1)
            {
                var menu = Object.FindAnyObjectByType<MainMenu>();
                Require(menu != null, "Menu missing.");
                VerifyMenuArtwork(menu);
                if (stage == 0) { menu.ShowHelp(); Next(); return; }
                var help = menu.transform.Find(MainMenu.LayoutName + "/Home/How To Play");
                Require(help.Find("Q Key") != null && help.Find("Leave Shadow") != null, "Help is missing Q / Leave Shadow.");
                if (now - since < .6) return;
                ReferenceUiReview.Capture("fixed-help", 1280, 720);
                level = 0; stage = 0; since = now;
                SceneManager.LoadScene(LevelCatalog.GetSceneName(level));
                return;
            }
            var game = GameManager.Instance;
            if (game == null) return;
            switch (stage)
            {
                case 0:
                    player = Object.FindAnyObjectByType<PlayerMovement>().GetComponent<Rigidbody2D>();
                    var soundSettings = new SerializedObject(game);
                    Require(soundSettings.FindProperty("levelCompleteSound").objectReferenceValue != null &&
                        soundSettings.FindProperty("teleportSound").objectReferenceValue != null,
                        "Selected completion/teleport sounds are unassigned in " + game.gameObject.scene.name);
                    Require(!game.transform.Find("Gameplay Effects Audio").GetComponent<AudioSource>().isPlaying,
                        "Completion/teleport sound played during the map preview.");
                    Require(Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Count(listener => listener.enabled) == 1,
                        "Expected one audio listener.");
                    Require(Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Any(source => source.clip != null && source.isPlaying && !source.mute && source.volume > 0),
                        "No playing level audio in " + game.gameObject.scene.name);
                    VerifyVisual();
                    // Check physics-driven rotation as used by later rolling levels.
                    float rotation = player.rotation;
                    player.rotation = 73; player.transform.rotation = Quaternion.Euler(0, 0, 73);
                    Physics2D.SyncTransforms(); VerifyVisual();
                    player.rotation = rotation; player.transform.rotation = Quaternion.Euler(0, 0, rotation);
                    Physics2D.SyncTransforms();
                    Next();
                    break;
                case 1:
                    if (!game.CanPlayerMove) { since = now; return; }
                    if (now - since < 2) return;
                    VerifyVisual();
                    Camera camera = Camera.main;
                    Require(Quaternion.Angle(camera.transform.rotation, Quaternion.identity) < .01f, "Camera is rotated.");
                    Require(Mathf.Abs(camera.orthographicSize - 4) < .05f, "Follow zoom differs between levels.");
                    Vector3 footInView = camera.WorldToViewportPoint(player.GetComponentInChildren<CharacterVisual>().transform.position);
                    Require(footInView.y > .08f && footInView.y < .85f, "Camera clips the character at the map edge: " + footInView);
                    if (level == 1)
                    {
                        var floorArt = Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)
                            .First(r => r.enabled && r.sprite != null && r.sprite.name == "Bottom");
                        var floor = floorArt.GetComponentInParent<BoxCollider2D>();
                        // This border sprite has ten transparent pixels above its cyan surface.
                        float edgeY = (floorArt.sprite.rect.height - 10 - floorArt.sprite.pivot.y) / floorArt.sprite.pixelsPerUnit;
                        float paintedY = floorArt.transform.TransformPoint(new Vector3(0, edgeY, 0)).y;
                        float solidY = floor.transform.TransformPoint(floor.offset + Vector2.up * (floor.size.y * .5f)).y;
                        Require(Mathf.Abs(paintedY - solidY) < .02f, "Level 2's painted floor differs from its collision surface.");
                    }
                    var spawner = player.GetComponent<ShadowCloneSpawner>();
                    if (spawner != null)
                    {
                        spawner.RequestShadow();
                        var clone = spawner.CurrentShadow;
                        Require(clone != null, "Shadow failed to spawn.");
                        Physics2D.SyncTransforms();
                        var cloneArt = clone.GetComponentInChildren<CharacterVisual>();
                        Require(cloneArt != null, "Shadow is missing character alignment.");
                        cloneArt.AlignToBody();
                        Require(Quaternion.Angle(cloneArt.transform.rotation, Quaternion.identity) < .01f &&
                            Mathf.Abs(cloneArt.transform.position.y - clone.GetComponent<Collider2D>().bounds.min.y) < .02f,
                            "Shadow artwork is rotated or detached from its collider.");
                        clone.SetActive(false);
                    }
                    ReferenceUiReview.Capture("fixed-level-" + (level + 1), 1280, 720);
                    if (level != 3) { stage = 5; since = now; break; }
                    var portals = Object.FindObjectsByType<PortalController>(FindObjectsSortMode.None);
                    Require(portals.Length == 2, "Expected one linked portal pair.");
                    departure = portals.OrderBy(p => p.transform.position.y).First();
                    arrival = departure.destination.GetComponent<PortalController>();
                    var flip = Object.FindAnyObjectByType<MapFlipController>();
                    Require(departure.transform.IsChildOf(flip.GetSectionAt(departure.transform.position)) &&
                        arrival.transform.IsChildOf(flip.GetSectionAt(arrival.transform.position)), "Portals do not belong to rotating sections.");
                    portalBefore = departure.transform.position;
                    Invoke(flip, "BeginTurn"); Invoke(flip, "ApplyTurn", .5f);
                    Require(Vector3.Distance(portalBefore, departure.transform.position) > 1, "Portal stayed behind during flip.");
                    VerifyVisual();
                    flip.Stop();
                    Next();
                    break;
                case 2:
                    // Land at departure through real trigger callbacks after a flip.
                    Place(departure.transform.position);
                    Next();
                    break;
                case 3:
                    Require(Vector2.Distance(player.position, arrival.transform.position) < 2, "Portal failed after flip.");
                    Require(game.transform.Find("Gameplay Effects Audio").GetComponent<AudioSource>().isPlaying,
                        "Successful portal use did not play the confirmation sound.");
                    foreach (var portal in new[] { departure, arrival })
                    {
                        var art = portal.GetComponentsInChildren<SpriteRenderer>().Where(r => r.enabled).ToArray();
                        Require(art.Length > 0 && art.All(r => r.sortingOrder > 5), "Portal artwork is occluded.");
                        Require(portal.GetComponent<PulsingGlow>() != null, "Portal has no dark-mode light.");
                    }
                    ReferenceUiReview.Capture("fixed-level-4-portal-after-flip", 1280, 720);
                    Place(arrival.transform.position + Vector3.right * 2.5f);
                    Next();
                    break;
                case 4:
                    Place(arrival.transform.position);
                    Next();
                    break;
                case 5:
                    if (level == 3)
                    {
                        Require(Vector2.Distance(player.position, departure.transform.position) < 2, "Return portal failed.");
                        Require(game.transform.Find("Gameplay Effects Audio").GetComponent<AudioSource>().isPlaying,
                            "Return portal use did not play the confirmation sound.");
                    }
                    File.AppendAllText("UIReview/gameplay-presentation.txt", "PASS level " + (level + 1) + ": ambient audio; upright, uniform character; shoe-aligned idle/walk frames; camera follow" +
                        (level == 3 ? "; portal flip attachment and round trip" : "") + ".\n");
                    if (++level < LevelCatalog.Count)
                    {
                        SceneManager.LoadScene(LevelCatalog.GetSceneName(level)); stage = 0; since = now;
                    }
                    else Finish(null);
                    break;
            }
        }
        catch (Exception exception) { Finish(exception.ToString()); }
    }
    private static void Finish(string error)
    {
        SessionState.SetBool(Running, false);
        File.AppendAllText("UIReview/gameplay-presentation.txt", error == null ? "GAMEPLAY_PRESENTATION_CHECKS_SUCCESS\n" : "FAILED: " + error);
        if (error != null) Debug.LogError(error);
        else Debug.Log("GAMEPLAY_PRESENTATION_CHECKS_SUCCESS");
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
