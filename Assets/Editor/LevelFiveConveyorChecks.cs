using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

// Actual player motor and authored geometry, stepped at the game's fixed timestep.
public static class LevelFiveConveyorChecks
{
    private static readonly List<string> report = new List<string>();
    private static PlayerMovement movement;
    private static Rigidbody2D body;
    private static CircleCollider2D actor;
    private static MethodInfo motor;
    private static FieldInfo steering;
    private static Collider2D[] colliders;
    private static bool[] enabledColliders;

    public static void Run()
    {
        var previousMode = Physics2D.simulationMode;
        Directory.CreateDirectory("UIReview/Level5");
        try
        {
            report.Clear();
            EditorSceneManager.OpenScene("Assets/Scenes/Level4.unity");
            Physics2D.simulationMode = SimulationMode2D.Script;
            movement = Object.FindAnyObjectByType<PlayerMovement>();
            body = movement.GetComponent<Rigidbody2D>();
            actor = movement.GetComponent<CircleCollider2D>();
            var data = new SerializedObject(movement);
            data.FindProperty("jumpSound").objectReferenceValue = null;
            data.ApplyModifiedPropertiesWithoutUndo();
            typeof(PlayerMovement).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(movement, null);
            motor = typeof(PlayerMovement).GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            steering = typeof(PlayerMovement).GetField("steer", BindingFlags.Instance | BindingFlags.NonPublic);
            body.interpolation = RigidbodyInterpolation2D.None;
            var belts = Object.FindObjectsByType<SurfaceEffector2D>(FindObjectsSortMode.None).OrderBy(b => b.name).ToArray();
            Require(belts.Length == 4, "Expected four level 5 conveyors.");
            colliders = Object.FindObjectsByType<Collider2D>(FindObjectsSortMode.None);
            enabledColliders = colliders.Select(c => c.enabled).ToArray();
            var map = Object.FindAnyObjectByType<MapFlipController>().MapRoot;
            foreach (float angle in new[] { 0f, 180f })
            {
                map.rotation = Quaternion.Euler(0, 0, angle);
                SetCollision(null);
                foreach (var belt in belts)
                {
                    var box = belt.GetComponent<BoxCollider2D>();
                    SetCollision(box);
                    float left = Drive(belt, -1), right = Drive(belt, 1);
                    Require(left < -.3f && right > .3f,
                        $"Steering is overridden on {belt.name} at {angle}: left={left:F3}, right={right:F3}");
                    Spawn(belt);
                    float start = body.position.x;
                    for (int i = 0; i < 24; i++) Step();
                    float carry = body.position.x - start;
                    float expected = Mathf.Sign(belt.transform.right.x * belt.speed);
                    Require(carry * expected > .08f, "Idle player is not carried in the belt's direction: " + belt.name);
                    Spawn(belt);
                    movement.RequestJump(); Step();
                    Require(body.linearVelocity.y > 5f, "Player cannot jump off " + belt.name);
                    CheckCargo(belt);
                    SetCollision(null);
                    float escapeLeft = Drive(belt, -1), escapeRight = Drive(belt, 1);
                    Require(escapeLeft < -.3f || escapeRight > .3f,
                        "Player is pinned in both directions by real level geometry on " + belt.name);
                    report.Add($"PASS {angle} degrees, {belt.name}: steer left={left:F2}, right={right:F2}; idle carry={carry:F2}; jump and cargo carry; in-level escape left={escapeLeft:F2}, right={escapeRight:F2}.");
                }
                if (angle == 180f) CheckReportedPin(belts.Single(b => b.name == "S4 / rising escalator"));
            }
            report.Add("LEVEL5_CONVEYOR_CHECKS_SUCCESS");
            Debug.Log("LEVEL5_CONVEYOR_CHECKS_SUCCESS");
        }
        catch (Exception error)
        {
            report.Add("FAILED: " + error);
            throw;
        }
        finally
        {
            Physics2D.simulationMode = previousMode;
            File.WriteAllLines("UIReview/Level5/conveyor-checks.txt", report);
        }
    }

    private static void Require(bool valid, string message)
    { if (!valid) throw new InvalidOperationException(message); }

    private static void SetCollision(BoxCollider2D onlyBelt)
    {
        for (int i = 0; i < colliders.Length; i++)
            colliders[i].enabled = enabledColliders[i] && (onlyBelt == null || colliders[i] == actor || colliders[i] == onlyBelt);
        Physics2D.SyncTransforms();
        foreach (var composite in Object.FindObjectsByType<CompositeCollider2D>(FindObjectsSortMode.None))
            if (composite.enabled) composite.GenerateGeometry();
    }

    private static Vector2 SpawnPoint(SurfaceEffector2D belt)
    {
        var box = belt.GetComponent<BoxCollider2D>();
        Vector2 normal = belt.transform.up;
        if (normal.y < 0) normal = -normal;
        float radius = actor.radius * Mathf.Abs(actor.transform.lossyScale.x);
        float halfThickness = box.transform.TransformVector(Vector3.up * box.size.y * .5f).magnitude;
        return (Vector2)box.transform.TransformPoint(box.offset) + normal * (halfThickness + radius + .035f);
    }

    private static void Spawn(SurfaceEffector2D belt)
    {
        body.simulated = true;
        body.rotation = 0; body.transform.rotation = Quaternion.identity;
        body.position = SpawnPoint(belt) - (Vector2)actor.transform.TransformVector(actor.offset);
        body.transform.position = body.position;
        body.linearVelocity = Vector2.zero; body.angularVelocity = 0;
        steering.SetValue(movement, 0f);
        typeof(PlayerMovement).GetField("jumpRequestedUntil", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(movement, float.NegativeInfinity);
        typeof(PlayerMovement).GetField("groundedUntil", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(movement, float.NegativeInfinity);
        Physics2D.SyncTransforms();
        for (int i = 0; i < 8; i++) Step();
    }

    private static float Drive(SurfaceEffector2D belt, int direction)
    {
        Spawn(belt);
        Vector2 start = body.position;
        steering.SetValue(movement, (float)direction);
        for (int i = 0; i < 24; i++) Step();
        return body.position.x - start.x;
    }

    private static void CheckCargo(SurfaceEffector2D belt)
    {
        body.simulated = false;
        var cargo = new GameObject("Conveyor cargo fixture");
        var circle = cargo.AddComponent<CircleCollider2D>();
        circle.radius = actor.radius * Mathf.Abs(actor.transform.lossyScale.x);
        circle.sharedMaterial = actor.sharedMaterial;
        var rigidbody = cargo.AddComponent<Rigidbody2D>();
        rigidbody.gravityScale = body.gravityScale;
        rigidbody.sharedMaterial = body.sharedMaterial;
        rigidbody.position = SpawnPoint(belt);
        Physics2D.SyncTransforms();
        Vector2 start = rigidbody.position;
        for (int i = 0; i < 30; i++) Physics2D.Simulate(Time.fixedDeltaTime);
        Require(Mathf.Abs(rigidbody.position.x - start.x) > .05f, "Conveyor no longer carries loose bodies: " + belt.name);
        Object.DestroyImmediate(cargo);
        body.simulated = true;
    }

    private static void CheckReportedPin(SurfaceEffector2D belt)
    {
        SetCollision(null);
        float fixedForce = belt.forceScale;
        belt.forceScale = 1f;
        float oldEscape = Drive(belt, -1);
        Require(Mathf.Abs(oldEscape) < .08f, "Could not reproduce the original ceiling pin.");
        Vector2 pinned = body.position;
        Capture("conveyor-before");
        belt.forceScale = fixedForce;
        steering.SetValue(movement, -1f);
        for (int i = 0; i < 30; i++) Step();
        float retreat = pinned.x - body.position.x;
        Require(retreat > .8f, "Player cannot retreat from the reported pin after the fix: " + retreat);
        Capture("conveyor-after");
        report.Add($"PASS reported ceiling pin: original leftward escape={oldEscape:F3}; fixed player retreats {retreat:F2} units in 0.6 seconds.");
    }

    private static void Capture(string name)
    {
        movement.GetComponentInChildren<CharacterVisual>().AlignToBody();
        Camera.main.orthographicSize = 4;
        Vector3 centre = actor.transform.TransformPoint(actor.offset);
        Camera.main.transform.position = centre + new Vector3(0, .6f, -10);
        ReferenceUiReview.Capture("Level5/" + name, 1280, 720);
    }

    private static void Step()
    {
        motor.Invoke(movement, null);
        Physics2D.Simulate(Time.fixedDeltaTime);
    }
}
