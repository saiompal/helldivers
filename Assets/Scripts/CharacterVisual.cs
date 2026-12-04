using UnityEngine;

// The shoes are the pivot of every character sprite. Keep that pivot on the
// physical body's bottom, even when a rolling body rotates beneath the artwork.
// Runs after PlayerMovement has selected this frame's sprite.
[DefaultExecutionOrder(100)]
public sealed class CharacterVisual : MonoBehaviour
{
    private Collider2D bodyCollider;

    private void LateUpdate() => AlignToBody();

    public void AlignToBody()
    {
        if (bodyCollider == null)
            bodyCollider = GetComponentInParent<Collider2D>();
        if (bodyCollider == null) return;

        Transform body = bodyCollider.transform;
        Vector3 center = body.TransformPoint(bodyCollider.offset);
        float halfHeight;
        if (bodyCollider is BoxCollider2D box)
        {
            // Transform the extents explicitly: Collider.bounds can be empty
            // while map turns temporarily suspend rigidbody simulation.
            halfHeight = Mathf.Abs(body.TransformVector(Vector3.right * box.size.x * .5f).y) +
                         Mathf.Abs(body.TransformVector(Vector3.up * box.size.y * .5f).y);
        }
        else if (bodyCollider is CircleCollider2D circle)
        {
            Vector3 scale = body.lossyScale;
            halfHeight = circle.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        }
        else return;

        transform.SetPositionAndRotation(
            new Vector3(center.x, center.y - halfHeight, body.position.z), Quaternion.identity);
    }
}
