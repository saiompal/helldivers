using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

public static class LevelSixGeometryChecks
{
    private const string ScenePath = "Assets/Scenes/ShadowLevel 2.unity";
    [Serializable] private class Entry
    {
        public string path, type, id, composite, sprite, material;
        public bool enabled, trigger;
        public Vector3 position, size, localPosition, localScale;
        public Vector2 offset, colliderSize;
    }
    [Serializable] private class AuditData { public List<Entry> colliders = new List<Entry>(); public List<Entry> renderers = new List<Entry>(); }
    private static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;
    private static string Id(Object value) => GlobalObjectId.GetGlobalObjectIdSlow(value).ToString();
    private static readonly Dictionary<Texture2D, Texture2D> readable = new Dictionary<Texture2D, Texture2D>();

    public static void Repair()
    {
        Directory.CreateDirectory("UIReview/Level6");
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/CustomShaderGraph/Level6TexturedSpriteLit.shadergraph");
        Require(shader != null, "Missing level 6 shader.");
        const string folder = "Assets/Art/Materials/Level6";
        if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Art/Materials", "Level6");
        var variants = new Dictionary<Material, Material>();
        var report = new System.Text.StringBuilder();
        int walls = 0;
        foreach (var box in Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None))
        {
            var renderer = box.GetComponent<SpriteRenderer>();
            if (renderer == null || !renderer.enabled || box.isTrigger ||
                (box.compositeOperation != Collider2D.CompositeOperation.Merge && box.GetComponent<ButtonControlledWall>() == null)) continue;
            var original = renderer.sharedMaterial;
            if (original == null || !original.HasProperty("_Base_Texture")) continue;
            if (!variants.TryGetValue(original, out var variant))
            {
                string currentPath = AssetDatabase.GetAssetPath(original);
                string assetPath = currentPath.StartsWith(folder + "/") ? currentPath : folder + "/" + original.name + " Level6.mat";
                variant = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (variant == null) { variant = new Material(original); AssetDatabase.CreateAsset(variant, assetPath); }
                variant.shader = shader;
                var texture = original.GetTexture("_Base_Texture") as Texture2D;
                Require(texture != null, "Missing wall texture on " + original.name);
                Rect crop = SolidCrop(Read(texture));
                variant.SetTextureScale("_Base_Texture", crop.size);
                variant.SetTextureOffset("_Base_Texture", crop.position);
                EditorUtility.SetDirty(variant);
                report.AppendLine(original.name + ": visible UV rect " + crop);
                variants.Add(original, variant);
            }
            renderer.sharedMaterial = variant;
            walls++;
        }
        foreach (var box in Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None))
        {
            if (!box.name.StartsWith("Perimeter / ")) continue;
            var art = box.GetComponentsInChildren<SpriteRenderer>().Single(r => r.enabled);
            Vector3 inward = box.name.EndsWith("floor") ? Vector3.up : box.name.EndsWith("ceiling") ? Vector3.down :
                box.name.EndsWith("west") ? Vector3.right : Vector3.left;
            float painted = CyanEdge(art, inward);
            Bounds bounds = BoxBounds(box);
            float solid = Vector3.Dot(bounds.center, inward) + Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(inward.x), Mathf.Abs(inward.y), 0));
            float shift = solid - painted;
            art.transform.position += inward * shift;
            report.AppendLine(box.name + ": move artwork inward " + shift.ToString("F4") + " units");
        }
        foreach (var composite in Object.FindObjectsByType<CompositeCollider2D>(FindObjectsSortMode.None)) composite.GenerateGeometry();
        Physics2D.SyncTransforms();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        report.AppendLine("Updated " + walls + " solid wall/gate renderers with " + variants.Count + " level-specific materials. Collision layout preserved.");
        File.WriteAllText("UIReview/Level6/repair.txt", report.ToString());
        ReleaseReadbacks();
        Verify();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Bounds BoxBounds(BoxCollider2D box)
    {
        Vector3 x = box.transform.TransformVector(Vector3.right * box.size.x);
        Vector3 y = box.transform.TransformVector(Vector3.up * box.size.y);
        return new Bounds(box.transform.TransformPoint(box.offset), new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x), Mathf.Abs(x.y) + Mathf.Abs(y.y), 0));
    }

    private static Texture2D Read(Texture2D texture)
    {
        if (readable.TryGetValue(texture, out var cpu)) return cpu;
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        Graphics.Blit(texture, target);
        RenderTexture.active = target;
        cpu = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false, true);
        cpu.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0); cpu.Apply();
        RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target);
        readable.Add(texture, cpu); return cpu;
    }
    private static Rect SolidCrop(Texture2D texture)
    {
        int minX = 0, maxX = texture.width - 1, minY = 0, maxY = texture.height - 1;
        for (int y = texture.height / 5; y < texture.height * 4 / 5; y += Mathf.Max(1, texture.height / 48))
        {
            int left = 0, right = texture.width - 1;
            while (left < right && texture.GetPixel(left, y).a < .8f) left++;
            while (right > left && texture.GetPixel(right, y).a < .8f) right--;
            minX = Mathf.Max(minX, left); maxX = Mathf.Min(maxX, right);
        }
        for (int x = texture.width / 5; x < texture.width * 4 / 5; x += Mathf.Max(1, texture.width / 48))
        {
            int bottom = 0, top = texture.height - 1;
            while (bottom < top && texture.GetPixel(x, bottom).a < .8f) bottom++;
            while (top > bottom && texture.GetPixel(x, top).a < .8f) top--;
            minY = Mathf.Max(minY, bottom); maxY = Mathf.Min(maxY, top);
        }
        Require(maxX - minX > texture.width * .5f && maxY - minY > texture.height * .5f, "Wall texture has no continuous solid core: " + texture.name);
        return new Rect((minX + .5f) / texture.width, (minY + .5f) / texture.height,
            (maxX - minX) / (float)texture.width, (maxY - minY) / (float)texture.height);
    }
    private static float CyanEdge(SpriteRenderer art, Vector3 inward)
    {
        Sprite sprite = art.sprite; var texture = Read(sprite.texture); Rect rect = sprite.rect;
        Vector3 localDirection = art.transform.InverseTransformDirection(inward);
        bool vertical = Mathf.Abs(localDirection.y) > Mathf.Abs(localDirection.x);
        float edge = float.NegativeInfinity;
        for (int y = Mathf.CeilToInt(rect.yMin); y < rect.yMax; y++)
        for (int x = Mathf.CeilToInt(rect.xMin); x < rect.xMax; x++)
        {
            float along = vertical ? (x - rect.x) / rect.width : (y - rect.y) / rect.height;
            if (along < .4f || along > .6f) continue;
            Color color = texture.GetPixel(x, y);
            if (color.a < .8f || color.g < .4f || color.b < .4f || color.r > color.g * .5f) continue;
            Vector3 local = new Vector3((x + .5f - rect.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                (y + .5f - rect.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0);
            edge = Mathf.Max(edge, Vector3.Dot(art.transform.TransformPoint(local), inward));
        }
        Require(!float.IsNegativeInfinity(edge), "No cyan walking edge found on " + art.transform.parent.name);
        return edge;
    }
    private static void ReleaseReadbacks()
    {
        foreach (var texture in readable.Values) Object.DestroyImmediate(texture);
        readable.Clear();
    }

    public static bool IsWallPaintedAt(BoxCollider2D box, Vector2 worldPoint)
    {
        Vector2 local = (Vector2)box.transform.InverseTransformPoint(worldPoint) - box.offset;
        Vector2 half = box.size * .5f;
        Vector3 scale = box.transform.lossyScale;
        if (Mathf.Abs(local.x) > half.x + .015f / Mathf.Abs(scale.x) ||
            Mathf.Abs(local.y) > half.y + .015f / Mathf.Abs(scale.y)) return false;
        if (box.name.StartsWith("Perimeter / ")) return true; // Cyan edges are checked separately.
        var renderer = box.GetComponent<SpriteRenderer>();
        if (renderer == null || !renderer.enabled || !renderer.sharedMaterial.HasProperty("_Base_Texture")) return false;
        var material = renderer.sharedMaterial;
        var texture = Read((Texture2D)material.GetTexture("_Base_Texture"));
        Vector2 uv = new Vector2(Mathf.Clamp01(local.x / box.size.x + .5f), Mathf.Clamp01(local.y / box.size.y + .5f));
        uv = Vector2.Scale(uv, material.GetTextureScale("_Base_Texture")) + material.GetTextureOffset("_Base_Texture");
        return texture.GetPixelBilinear(uv.x, uv.y).a > .7f;
    }

    public static void Verify()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Physics2D.SyncTransforms();
        int checkedEdges = 0;
        foreach (var box in Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None))
        {
            var renderer = box.GetComponent<SpriteRenderer>();
            if (renderer == null || !renderer.enabled || box.isTrigger ||
                (box.compositeOperation != Collider2D.CompositeOperation.Merge && box.GetComponent<ButtonControlledWall>() == null)) continue;
            var material = renderer.sharedMaterial;
            Require(material.shader.name.Contains("Level6TexturedSpriteLit"), "Solid wall is using padded art: " + Id(box));
            var texture = Read((Texture2D)material.GetTexture("_Base_Texture"));
            Vector2 scale = material.GetTextureScale("_Base_Texture"), offset = material.GetTextureOffset("_Base_Texture");
            foreach (float t in new[] { .2f, .5f, .8f })
            foreach (Vector2 uv in new[] { new Vector2(0, t), new Vector2(1, t), new Vector2(t, 0), new Vector2(t, 1) })
            {
                Vector2 pixel = Vector2.Scale(uv, scale) + offset;
                Require(texture.GetPixelBilinear(pixel.x, pixel.y).a > .7f, "Transparent collision edge on " + Id(box));
                checkedEdges++;
            }
        }
        foreach (var box in Object.FindObjectsByType<BoxCollider2D>(FindObjectsSortMode.None).Where(b => b.name.StartsWith("Perimeter / ")))
        {
            var art = box.GetComponentsInChildren<SpriteRenderer>().Single(r => r.enabled);
            Vector3 inward = box.name.EndsWith("floor") ? Vector3.up : box.name.EndsWith("ceiling") ? Vector3.down : box.name.EndsWith("west") ? Vector3.right : Vector3.left;
            Bounds bounds = BoxBounds(box);
            float solid = Vector3.Dot(bounds.center, inward) + Vector3.Dot(bounds.extents, new Vector3(Mathf.Abs(inward.x), Mathf.Abs(inward.y), 0));
            Require(Mathf.Abs(CyanEdge(art, inward) - solid) < .015f, "Perimeter art does not match collider: " + box.name);
        }
        ReleaseReadbacks();
        Capture("after-art", false);
        Capture("after-colliders", true);
        File.WriteAllText("UIReview/Level6/geometry-checks.txt", "PASS: " + checkedEdges + " opaque wall/gate edge samples; four perimeter contact edges aligned.\n");
        Debug.Log("LEVEL6_GEOMETRY_CHECKS_SUCCESS");
    }

    public static void Audit()
    {
        Directory.CreateDirectory("UIReview/Level6");
        EditorSceneManager.OpenScene(ScenePath);
        Physics2D.SyncTransforms();
        var data = new AuditData();
        foreach (var c in Object.FindObjectsByType<Collider2D>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var entry = new Entry { path = PathOf(c.transform), type = c.GetType().Name, id = Id(c), enabled = c.enabled && c.gameObject.activeInHierarchy,
                trigger = c.isTrigger, position = c.bounds.center, size = c.bounds.size, offset = c.offset, composite = c.compositeOperation.ToString(),
                localPosition = c.transform.localPosition, localScale = c.transform.localScale };
            if (c is BoxCollider2D box) entry.colliderSize = box.size;
            if (c is CompositeCollider2D composite) entry.composite += ": " + composite.generationType + ", paths=" + composite.pathCount + ", points=" + composite.pointCount;
            data.colliders.Add(entry);
        }
        foreach (var r in Object.FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            data.renderers.Add(new Entry { path = PathOf(r.transform), type = "SpriteRenderer", id = Id(r), enabled = r.enabled && r.gameObject.activeInHierarchy,
                position = r.bounds.center, size = r.bounds.size, localPosition = r.transform.localPosition, localScale = r.transform.localScale,
                sprite = r.sprite != null ? r.sprite.name + " | " + AssetDatabase.GetAssetPath(r.sprite) : "null",
                material = r.sharedMaterial != null ? r.sharedMaterial.name + " | " + r.sharedMaterial.shader.name : "null" });
        File.WriteAllText("UIReview/Level6/audit-before.json", JsonUtility.ToJson(data, true));
        Capture("before-art", false);
        Capture("before-colliders", true);
        Debug.Log("LEVEL6_GEOMETRY_AUDIT_COMPLETE");
    }

    private static void Capture(string name, bool overlay)
    {
        foreach (var light in Object.FindObjectsByType<Light2D>(FindObjectsSortMode.None))
            if (light.lightType == Light2D.LightType.Global) { light.enabled = true; light.intensity = 1; }
        foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)) canvas.gameObject.SetActive(false);
        Camera camera = Camera.main;
        camera.transform.SetPositionAndRotation(new Vector3(0, 0, -10), Quaternion.identity);
        camera.orthographicSize = 16.5f;
        var lines = new List<GameObject>();
        if (overlay)
        {
            foreach (var c in Object.FindObjectsByType<Collider2D>(FindObjectsSortMode.None))
            {
                if (c.isTrigger || !c.enabled || c.GetComponent<PlayerMovement>() != null || c.compositeOperation != Collider2D.CompositeOperation.None) continue;
                if (c is CompositeCollider2D composite)
                {
                    for (int p = 0; p < composite.pathCount; p++)
                    {
                        Vector2[] points = new Vector2[composite.GetPathPointCount(p)]; composite.GetPath(p, points);
                        lines.Add(Draw(c.transform, points, Color.red));
                    }
                }
                else if (c is BoxCollider2D box)
                {
                    Vector2 h = box.size * .5f, o = box.offset;
                    lines.Add(Draw(c.transform, new[] { o + new Vector2(-h.x, -h.y), o + new Vector2(h.x, -h.y), o + new Vector2(h.x, h.y), o + new Vector2(-h.x, h.y) }, Color.yellow));
                }
            }
        }
        ReferenceUiReview.Capture("Level6/" + name, 1920, 1280);
        foreach (var line in lines) Object.DestroyImmediate(line);
    }
    private static GameObject Draw(Transform owner, Vector2[] points, Color color)
    {
        var go = new GameObject("Collider audit"); var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = new Material(Shader.Find("Sprites/Default")); line.startColor = line.endColor = color;
        line.startWidth = line.endWidth = .035f; line.sortingOrder = 1000; line.loop = true; line.useWorldSpace = true;
        line.positionCount = points.Length;
        for (int i = 0; i < points.Length; i++) { Vector3 point = owner.TransformPoint(points[i]); point.z = -1; line.SetPosition(i, point); }
        return go;
    }
}
