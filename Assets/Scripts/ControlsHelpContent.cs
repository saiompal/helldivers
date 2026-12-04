using TMPro;
using UnityEngine;

// Shared control rows for the menu and the in-game help panel.
public static class ControlsHelpContent
{
    public static void BuildRows(Transform root, float firstY, float spacing, bool mobile = false)
    {
        if (mobile)
        {
            Row(root, "Tilt", "Move Left / Right", firstY);
            Row(root, "Tap", "Jump", firstY - spacing);
            Row(root, "LIGHT", "Reveal the Map", firstY - 2 * spacing);
            Row(root, "CLONE", "Leave Shadow", firstY - 3 * spacing);
            return;
        }
        Key(root, "A", new Vector2(-220, firstY), 62);
        GameUi.Text("Plus", root, "+", 25, new Vector2(-171, firstY), new Vector2(30, 45));
        Key(root, "D", new Vector2(-121, firstY), 62);
        Description(root, "Move Left / Right", firstY);
        Row(root, "Space", "Jump", firstY - spacing);
        Row(root, "F", "Use Light", firstY - 2 * spacing);
        Row(root, "Q", "Leave Shadow", firstY - 3 * spacing);
        Row(root, "R", "Restart", firstY - 4 * spacing);
    }
    private static void Row(Transform root, string key, string label, float y)
    {
        Key(root, key, new Vector2(-170, y), key.Length > 1 ? 164 : 62);
        Description(root, label, y);
    }
    private static void Key(Transform root, string value, Vector2 position, float width)
    {
        var key = GameUi.Shape(value + " Key", root, UiShapeGraphic.Shape.Rounded, position,
            new Vector2(width, 54), Color.clear, GameUi.White, 2.4f, 8);
        GameUi.Text("Label", key.transform, value, 29, Vector2.zero, new Vector2(width, 54));
    }
    private static void Description(Transform root, string value, float y)
    {
        var label = GameUi.Text(value, root, value, 25, new Vector2(120, y), new Vector2(275, 54));
        label.alignment = TextAlignmentOptions.MidlineLeft;
    }
}
