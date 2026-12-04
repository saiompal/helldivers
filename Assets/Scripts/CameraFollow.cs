using UnityEngine;

// Shows the whole map during memorization, then follows the player in the dark.
// The visible play area accounts for the HUD above it.
[RequireComponent(typeof(Camera))]
public class CameraFollow : MonoBehaviour
{
    [Header("Scene References")]
    [SerializeField] private Transform target;
    [Tooltip("A sprite covering the whole map, used to keep the camera inside it.")]
    [SerializeField] private SpriteRenderer mapBounds;
    [SerializeField] private SpriteRenderer[] sectionBounds = System.Array.Empty<SpriteRenderer>();
    [Tooltip("Optional. The camera locks onto the player while the map turns.")]
    [SerializeField] private MapFlipController mapFlip;

    [Header("Level Overview")]
    [Tooltip("Opt in for maps that need their overview fitted at runtime.")]
    [SerializeField] private bool autoFitThisLevel;
    [SerializeField, Min(0f)] private float overviewPadding = .35f;
    [SerializeField, Range(0f, .4f)] private float minimumTopShare;
    [SerializeField, Range(0f, .4f)] private float minimumBottomShare;

    [Header("Zoom")]
    [Tooltip("Orthographic size while following. Smaller shows less of the map.")]
    [SerializeField, Min(1f)] private float followSize = 4f;
    [Tooltip("Temporary wider view while an F light reveal is active.")]
    [SerializeField, Min(1f)] private float revealSize = 8f;
    [SerializeField, Min(0.05f)] private float revealZoomSeconds = 0.25f;
    [SerializeField, Min(0.05f)] private float zoomSeconds = 1f;
    [SerializeField, Min(0f)] private float followSmoothing = 0.12f;
    [Tooltip("Small movements inside this area do not move the camera.")]
    [SerializeField] private Vector2 followDeadZone = new Vector2(.5f, .7f);
    [SerializeField, Min(.01f)] private float verticalFollowSmoothing = .2f;
    [Tooltip("Optional map confinement. Off keeps gameplay framing centred on the player at map edges and after flips.")]
    [SerializeField] private bool confineFollowToMap;
    [Tooltip("Minimum space around the player when clamping to the map artwork.")]
    [SerializeField, Min(0f)] private float playerEdgePadding = 1.5f;

    [Header("HUD")]
    [Tooltip("Share of the screen height covered by the top HUD bar.")]
    [SerializeField, Range(0f, 0.5f)] private float topBarShare;
    [Tooltip("Share of the screen height covered by the bottom HUD bar.")]
    [SerializeField, Range(0f, 0.5f)] private float bottomBarShare;

    private Camera view;
    private Vector3 overviewPosition;
    private float overviewSize;
    private float blend;
    private float targetBlend;
    private float currentFollowSize;
    private float targetFollowSize;
    private Vector2 focus;
    private Vector2 focusVelocity;
    private Vector2 followPosition;
    private Vector2 turnCameraOffset;
    private Collider2D targetCollider;
    private float revealVelocity;
    private bool wasTurning;
    private bool fitCompletion;
    private float TopShare => autoFitThisLevel ? Mathf.Max(topBarShare, minimumTopShare) : topBarShare;
    private float BottomShare => autoFitThisLevel ? Mathf.Max(bottomBarShare, minimumBottomShare) : bottomBarShare;
    public bool IsOverviewSettled => targetBlend == 0f && blend <= .001f;

    private void Awake()
    {
        view = GetComponent<Camera>();

        // The level builder frames the whole map, so that's the overview.
        overviewPosition = transform.position;
        overviewSize = view.orthographicSize;
        currentFollowSize = followSize;
        targetFollowSize = followSize;

        if (target != null)
        {
            targetCollider = target.GetComponent<Collider2D>();
            focus = PlayerCenter();
            followPosition = PositionFor(focus, followSize);
        }
    }

    public void FollowPlayer()
    {
        targetBlend = 1f;
    }

    public void SnapToPlayer()
    {
        if (target == null) return;
        focus = PlayerCenter();
        focusVelocity = Vector2.zero;
        wasTurning = false;
        if (view != null)
        {
            followPosition = PositionFor(focus, view.orthographicSize);
            if (targetBlend > 0f) transform.position = new Vector3(followPosition.x, followPosition.y, transform.position.z);
        }
    }

    public void ShowOverview(float footerShare = 0f)
    {
        if (footerShare > 0)
        {
            bottomBarShare = Mathf.Clamp(footerShare, 0, .5f);
            fitCompletion = true;
        }
        targetBlend = 0f;
    }

    public void SetRevealView(bool revealing)
    {
        targetFollowSize = revealing ? revealSize : followSize;
    }

    public void SetHudShares(float topShare, float bottomShare)
    {
        topBarShare = Mathf.Clamp(topShare, 0f, 0.5f);
        bottomBarShare = Mathf.Clamp(bottomShare, 0f, 0.5f);
    }

    private void LateUpdate() => Tick(Time.deltaTime);

    private void Tick(float deltaTime)
    {
        // SmoothDamp must not run with zero delta time: its velocity can become
        // NaN, which would corrupt the follow state when a paused game resumes.
        if (deltaTime <= 0f || (GameManager.Instance != null && GameManager.Instance.IsPaused)) return;
        if ((fitCompletion || autoFitThisLevel) && mapBounds != null)
        {
            Bounds bounds = mapBounds.bounds;
            float padding = autoFitThisLevel ? overviewPadding : .35f;
            overviewSize = Mathf.Max((bounds.extents.y + padding) / Mathf.Max(.05f, 1f - TopShare - BottomShare),
                (bounds.extents.x + padding) / Mathf.Max(.1f, view.aspect));
            overviewPosition = new Vector3(bounds.center.x,
                bounds.center.y + overviewSize * (TopShare - BottomShare), transform.position.z);
        }
        if (target == null)
        {
            return;
        }

        blend = Mathf.MoveTowards(blend, targetBlend, deltaTime / zoomSeconds);
        float eased = blend * blend * (3f - 2f * blend);
        currentFollowSize = Mathf.SmoothDamp(currentFollowSize, targetFollowSize,
            ref revealVelocity, revealZoomSeconds, Mathf.Infinity, deltaTime);
        float size = Mathf.Lerp(overviewSize, currentFollowSize, eased);
        Vector2 actor = PlayerCenter();

        // While the map turns the player swings across it, so follow them
        // exactly; smoothing would sweep the view over the whole map.
        bool turning = mapFlip != null && mapFlip.IsTurning;
        if (turning && targetBlend > 0f)
        {
            // Keep the player's screen position steady throughout the turn.
            // Rotating sprite AABBs must not reclamp the view midway through it.
            if (!wasTurning) turnCameraOffset = (Vector2)transform.position - actor;
            followPosition = actor + turnCameraOffset;
            focus = actor;
            focusVelocity = Vector2.zero;
            wasTurning = true;
            view.orthographicSize = size;
            transform.position = new Vector3(followPosition.x, followPosition.y, transform.position.z);
            return;
        }
        if (wasTurning)
        {
            focus = (Vector2)transform.position - Vector2.up * (size * (TopShare - BottomShare));
            wasTurning = false;
        }
        focus.x = Mathf.Clamp(focus.x, actor.x - Mathf.Max(0, followDeadZone.x), actor.x + Mathf.Max(0, followDeadZone.x));
        focus.y = Mathf.Clamp(focus.y, actor.y - Mathf.Max(0, followDeadZone.y), actor.y + Mathf.Max(0, followDeadZone.y));

        Vector2 desired = PositionFor(focus, size);
        if (followSmoothing <= 0f)
        {
            followPosition = desired;
            focusVelocity = Vector2.zero;
        }
        else
        {
            // Smooth after clamping, so edges, zooms and section changes cannot
            // bypass damping. Catch up gently on a long fall to retain visibility.
            float verticalGap = Mathf.Abs(actor.y - (followPosition.y - size * (TopShare - BottomShare)));
            float verticalTime = Mathf.Lerp(verticalFollowSmoothing, .06f, Mathf.InverseLerp(1f, 2.5f, verticalGap));
            followPosition.x = Mathf.SmoothDamp(followPosition.x, desired.x, ref focusVelocity.x,
                followSmoothing, Mathf.Infinity, deltaTime);
            followPosition.y = Mathf.SmoothDamp(followPosition.y, desired.y, ref focusVelocity.y,
                verticalTime, Mathf.Infinity, deltaTime);
        }

        view.orthographicSize = size;
        transform.position = Vector3.Lerp(overviewPosition,
            new Vector3(followPosition.x, followPosition.y, transform.position.z), eased);
    }

    private Vector2 PlayerCenter()
    {
        // A rolling body's transform orbits its offset collider. Following the
        // interpolated collider centre removes that small circular camera wobble.
        return targetCollider != null ? (Vector2)targetCollider.transform.TransformPoint(targetCollider.offset) : (Vector2)target.position;
    }

    // Where the camera sits to centre this point between the HUD bars at
    // this size, pushed back from the map edges where needed.
    private Vector3 PositionFor(Vector2 point, float size)
    {
        float halfWidth = size * view.aspect;
        float halfHeight = size * (1f - TopShare - BottomShare);

        if (confineFollowToMap && mapBounds != null)
        {
            Bounds map = mapBounds.bounds;
            float nearest = float.PositiveInfinity;
            foreach (SpriteRenderer section in sectionBounds)
            {
                if (section == null) continue;
                if (mapFlip != null && mapFlip.SectionRoots.Length > 0 &&
                    section.transform.IsChildOf(mapFlip.PlayerSection))
                {
                    map = section.bounds;
                    break;
                }
                float distance = ((Vector2)section.bounds.center - point).sqrMagnitude;
                if (distance < nearest) { nearest = distance; map = section.bounds; }
            }
            // Background art can end inside the physical perimeter. Keep the
            // player comfortably on screen even at those edges or after a portal.
            map.Encapsulate(new Bounds(point, Vector3.one * (2f * playerEdgePadding)));
            point.x = ClampToRange(point.x, map.min.x + halfWidth, map.max.x - halfWidth);
            point.y = ClampToRange(point.y, map.min.y + halfHeight, map.max.y - halfHeight);
        }

        float offsetY = size * (TopShare - BottomShare);
        return new Vector3(point.x, point.y + offsetY, transform.position.z);
    }

    // Centres the value if the view is wider than the range.
    private static float ClampToRange(float value, float min, float max)
    {
        return min > max ? (min + max) * 0.5f : Mathf.Clamp(value, min, max);
    }
}
