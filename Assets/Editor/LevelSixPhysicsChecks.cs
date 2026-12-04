using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Physical clearance and trigger fixtures; this is not a continuous puzzle solution.
[InitializeOnLoad]
public static class LevelSixPhysicsChecks
{
    private const string Running = "LevelSixPhysicsChecks.Running";
    private static int stage, buttonIndex;
    private static double started, since;
    private static string failure;
    private static MapFlipController flip;
    private static Rigidbody2D player;
    private static ShadowCloneSpawner spawner;
    private static PressureButtonSensor[] buttons;
    private static ButtonControlledWall[] gates;
    private static GameObject clone;
    private static readonly List<string> report = new List<string>();
    private static readonly Collider2D[] overlaps = new Collider2D[32];
    private static readonly ContactFilter2D solidFilter = new ContactFilter2D { useTriggers = false };

    static LevelSixPhysicsChecks()
    {
        EditorApplication.update += Tick;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (SessionState.GetBool(Running, false) && (type == LogType.Error || type == LogType.Exception)) failure = message;
        };
    }
    public static void Run()
    {
        Require(Environment.GetCommandLineArgs().Contains("-uiReviewSmoke"), "Pass -uiReviewSmoke to isolate progress and analytics.");
        Directory.CreateDirectory("UIReview/Level6");
        stage = -1; buttonIndex = 0; failure = null; report.Clear();
        started = since = EditorApplication.timeSinceStartup;
        EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity");
        SessionState.SetBool(Running, true);
        EditorApplication.EnterPlaymode();
    }
    private static void Require(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); }
    private static void Invoke(object value, string name) => value.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(value, null);
    private static void Next() { stage++; since = EditorApplication.timeSinceStartup; }
    private static Bounds BoxBounds(BoxCollider2D box)
    {
        Vector3 x = box.transform.TransformVector(Vector3.right * box.size.x), y = box.transform.TransformVector(Vector3.up * box.size.y);
        return new Bounds(box.transform.TransformPoint(box.offset), new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x), Mathf.Abs(x.y) + Mathf.Abs(y.y), 0));
    }
    private static bool Blocked(Vector2 point, float radius) => Physics2D.OverlapCircle(point, radius, solidFilter, overlaps) > 0;
    private static void Turn()
    {
        Invoke(flip, "BeginTurn"); flip.Stop(); player.simulated = false; Physics2D.SyncTransforms();
    }
    private static void CheckComposite()
    {
        var composite = Object.FindAnyObjectByType<CompositeCollider2D>();
        var boxes = composite.GetComponentsInChildren<BoxCollider2D>().Where(b => b.enabled && b.compositeOperation == Collider2D.CompositeOperation.Merge).ToArray();
        var matrices = boxes.Select(b => b.transform.worldToLocalMatrix).ToArray();
        var scales = boxes.Select(b => b.transform.lossyScale).ToArray();
        Bounds bounds = BoxBounds(boxes[0]); foreach (var b in boxes) bounds.Encapsulate(BoxBounds(b));
        int samples = 0, mismatches = 0;
        for (float y = bounds.min.y; y <= bounds.max.y; y += .19f)
        for (float x = bounds.min.x; x <= bounds.max.x; x += .19f)
        {
            bool contracted = false, expanded = false;
            Vector2 point = new Vector2(x, y);
            for (int i = 0; i < boxes.Length; i++)
            {
                Vector2 p = (Vector2)matrices[i].MultiplyPoint3x4(point) - boxes[i].offset;
                Vector2 h = boxes[i].size * .5f;
                float ex = .002f / Mathf.Abs(scales[i].x), ey = .002f / Mathf.Abs(scales[i].y);
                expanded |= Mathf.Abs(p.x) <= h.x + ex && Mathf.Abs(p.y) <= h.y + ey;
                contracted |= Mathf.Abs(p.x) < h.x - ex && Mathf.Abs(p.y) < h.y - ey;
            }
            bool actual = composite.OverlapPoint(point);
            if ((actual && !expanded) || (!actual && contracted)) mismatches++;
            samples++;
        }
        Require(mismatches == 0, "Composite has " + mismatches + " stale/invisible collision samples.");
        report.Add("PASS " + (flip.IsFlipped ? "flipped" : "upright") + ": " + samples + " composite-vs-source samples; no stale colliders.");
    }
    private static void CheckConnectivity()
    {
        foreach (var gate in gates) gate.GetComponent<Collider2D>().enabled = false;
        Physics2D.SyncTransforms();
        var perimeter = Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None).Where(b => b.name.StartsWith("Perimeter / ")).ToArray();
        Bounds bounds = BoxBounds(perimeter[0]); foreach (var box in perimeter) bounds.Encapsulate(BoxBounds(box));
        const float step = .14f;
        Vector2 min = (Vector2)bounds.min - Vector2.one * .5f;
        int width = Mathf.CeilToInt((bounds.size.x + 1) / step), height = Mathf.CeilToInt((bounds.size.y + 1) / step);
        float radius = player.GetComponent<CircleCollider2D>().radius * Mathf.Abs(player.transform.lossyScale.x) + .015f;
        var free = new bool[width * height];
        Vector2 Point(int index) => min + new Vector2(index % width, index / width) * step;
        for (int i = 0; i < free.Length; i++) free[i] = !Blocked(Point(i), radius);
        Vector2 spawn = player.transform.TransformPoint(player.GetComponent<Collider2D>().offset);
        int seed = -1; float nearest = float.PositiveInfinity;
        for (int i = 0; i < free.Length; i++) if (free[i] && (Point(i) - spawn).sqrMagnitude < nearest) { nearest = (Point(i) - spawn).sqrMagnitude; seed = i; }
        Require(seed >= 0 && nearest < .6f * .6f, "Player spawn has no clear space.");
        var reached = new bool[free.Length]; var queue = new Queue<int>(); queue.Enqueue(seed); reached[seed] = true;
        while (queue.Count > 0)
        {
            int i = queue.Dequeue(), x = i % width, y = i / width;
            foreach (int j in new[] { x > 0 ? i - 1 : -1, x < width - 1 ? i + 1 : -1, y > 0 ? i - width : -1, y < height - 1 ? i + width : -1 })
                if (j >= 0 && free[j] && !reached[j]) { reached[j] = true; queue.Enqueue(j); }
        }
        foreach (var star in Object.FindObjectsByType<StarCollectible>(FindObjectsSortMode.None))
        {
            float pickupRadius = star.GetComponent<CircleCollider2D>().radius * Mathf.Abs(star.transform.lossyScale.x);
            float distance = float.PositiveInfinity;
            for (int i = 0; i < reached.Length; i++) if (reached[i]) distance = Mathf.Min(distance, (Point(i) - (Vector2)star.transform.position).sqrMagnitude);
            Require(distance < Mathf.Pow(radius + pickupRadius - .04f, 2), "Star is sealed behind geometry: " + star.name + ", nearest=" + Mathf.Sqrt(distance));
        }
        var exit = Object.FindAnyObjectByType<ExitTrigger>().GetComponent<Collider2D>();
        Require(Enumerable.Range(0, reached.Length).Any(i => reached[i] && exit.bounds.Contains(Point(i))), "Exit is sealed behind geometry.");
        report.Add("PASS " + (flip.IsFlipped ? "flipped" : "upright") + ": all five stars and exit share reachable free space with gates open (player radius + skin margin).");
        foreach (var gate in gates) gate.GetComponent<Collider2D>().enabled = true;
        Physics2D.SyncTransforms();
    }
    private static void CheckContactProbes()
    {
        int count = 0;
        float radius = player.GetComponent<CircleCollider2D>().radius * Mathf.Abs(player.transform.lossyScale.x);
        var solidBoxes = Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None)
            .Where(b => b.compositeOperation == Collider2D.CompositeOperation.Merge || b.GetComponent<ButtonControlledWall>() != null).ToArray();
        foreach (var box in solidBoxes)
        {
            if (box.compositeOperation != Collider2D.CompositeOperation.Merge && box.GetComponent<ButtonControlledWall>() == null) continue;
            foreach (Vector2 axis in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
            {
                if (box.name.StartsWith("Perimeter / "))
                {
                    Vector2 inward = box.name.EndsWith("floor") ? Vector2.up : box.name.EndsWith("ceiling") ? Vector2.down : box.name.EndsWith("west") ? Vector2.right : Vector2.left;
                    if (axis != inward) continue;
                }
                Vector2 normal = box.transform.TransformDirection(axis);
                Vector2 edge = box.transform.TransformPoint(box.offset + Vector2.Scale(axis, box.size) * .5f);
                Vector2 start = edge + normal * (radius + .06f);
                if (Blocked(start, radius)) continue;
                var hits = Physics2D.CircleCastAll(start, radius, -normal, .14f).Where(h => !h.collider.isTrigger).ToArray();
                Require(hits.Length > 0, "Missing collision surface on " + box.name);
                var hit = hits[0];
                if (Vector2.Dot(hit.normal, normal) < .99f) continue;
                // At a junction the composite can hit the adjoining wall first.
                // The actual contact must still land on visible art belonging to
                // one of its source rectangles, with only a small bevel tolerance.
                Vector2 paintedPoint = hit.point - hit.normal * .005f;
                Require(solidBoxes.Any(source => LevelSixGeometryChecks.IsWallPaintedAt(source, paintedPoint)),
                    "Collision has no visible wall artwork near " + hit.point + " (probe on " + box.name + ")");
                count++;
            }
        }
        Require(count > 50, "Not enough exposed contact surfaces checked: " + count);
        report.Add("PASS " + (flip.IsFlipped ? "flipped" : "upright") + ": " + count + " player-sized contact sweeps match wall faces.");
    }
    private static void Tick()
    {
        if (!SessionState.GetBool(Running, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        try
        {
            double now = EditorApplication.timeSinceStartup;
            Require(now - started < 160, "Level 6 physics checks timed out at " + stage);
            if (failure != null) throw new Exception(failure);
            if (now - since < .2f) return;
            var game = GameManager.Instance;
            switch (stage)
            {
                case -1:
                    SceneManager.LoadScene(LevelCatalog.GetSceneName(5)); Next(); break;
                case 0:
                    if (game == null || !game.CanPlayerMove) return;
                    flip = Object.FindAnyObjectByType<MapFlipController>(); flip.Stop();
                    player = Object.FindAnyObjectByType<PlayerMovement>().GetComponent<Rigidbody2D>(); player.simulated = false;
                    spawner = player.GetComponent<ShadowCloneSpawner>();
                    buttons = Object.FindObjectsByType<PressureButtonSensor>(FindObjectsSortMode.None).OrderBy(b => b.name).ToArray();
                    gates = Object.FindObjectsByType<ButtonControlledWall>(FindObjectsSortMode.None);
                    Require(buttons.Length == 5 && gates.Length == 8, "Unexpected pressure puzzle count.");
                    CheckComposite(); CheckConnectivity(); CheckContactProbes();
                    Turn(); CheckComposite(); CheckConnectivity(); CheckContactProbes();
                    Next(); break;
                case 1:
                    var button = buttons[buttonIndex];
                    if (button.transform.up.y < 0) Turn();
                    spawner.RequestShadow(); clone = spawner.CurrentShadow;
                    Require(clone != null, "Q shadow did not spawn.");
                    var body = clone.GetComponent<Rigidbody2D>(); var actor = clone.GetComponent<Collider2D>();
                    Physics2D.SyncTransforms(); Bounds pad = button.GetComponent<Collider2D>().bounds;
                    Vector2 shift = new Vector2(pad.center.x - actor.bounds.center.x, pad.max.y + .03f - actor.bounds.min.y);
                    body.position += shift; body.transform.position = body.position; body.linearVelocity = Vector2.zero;
                    Physics2D.SyncTransforms(); Next(); break;
                case 2:
                    if (now - since < .8) return;
                    var pressed = buttons[buttonIndex];
                    Require(pressed.IsPressed, "Shadow cannot physically press " + pressed.name);
                    var linked = gates.Where(g => new SerializedObject(g).FindProperty("button").objectReferenceValue == pressed).ToArray();
                    Require(linked.Length > 0 && linked.All(g => !g.GetComponent<Collider2D>().enabled), "Pressure gate still blocks passage for " + pressed.name);
                    report.Add("PASS " + pressed.name + ": physical shadow contact opens " + linked.Length + " gate(s).");
                    clone.SetActive(false); Next(); break;
                case 3:
                    if (now - since < .6) return;
                    var released = buttons[buttonIndex];
                    Require(!released.IsPressed, "Button failed to release: " + released.name);
                    Require(gates.Where(g => new SerializedObject(g).FindProperty("button").objectReferenceValue == released).All(g => g.GetComponent<Collider2D>().enabled),
                        "Pressure gate failed to close for " + released.name);
                    if (++buttonIndex < buttons.Length) { stage = 1; since = now; } else Finish(null);
                    break;
            }
        }
        catch (Exception exception) { Finish(exception.ToString()); }
    }
    private static void Finish(string error)
    {
        SessionState.SetBool(Running, false);
        File.WriteAllLines("UIReview/Level6/physics-checks.txt", report.Concat(new[] { error == null ? "LEVEL6_PHYSICS_CHECKS_SUCCESS" : "FAILED: " + error }));
        if (error == null) Debug.Log("LEVEL6_PHYSICS_CHECKS_SUCCESS"); else Debug.LogError(error);
        EditorApplication.Exit(error == null ? 0 : 1);
    }
}
