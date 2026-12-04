using UnityEngine;
using UnityEngine.InputSystem;

// Standard side-on controller used by every level. Horizontal movement uses
// acceleration instead of assigning velocity directly, so slopes, moving
// platforms, conveyors, and momentum all behave consistently.
[RequireComponent(typeof(Rigidbody2D))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Character Art")]
    [SerializeField] private SpriteRenderer playerArt;
    [SerializeField] private Sprite idleSprite;
    [SerializeField] private Sprite[] walkFrames = new Sprite[4];
    [SerializeField, Min(1f)] private float walkFramesPerSecond = 8f;
    private float walkPhase;

    protected virtual void LateUpdate()
    {
        UpdateJumpAudioPause();
        if (playerArt == null)
            return;

        bool steering = Active && body.simulated && Mathf.Abs(steer) > 0.01f;
        if (steering)
            playerArt.flipX = steer < 0f;

        if (steering && IsGrounded && walkFrames != null && walkFrames.Length > 0)
        {
            Sprite frame = walkFrames[(int)walkPhase % walkFrames.Length];
            if (frame != null)
                playerArt.sprite = frame;
            walkPhase = Mathf.Repeat(walkPhase + Time.deltaTime * walkFramesPerSecond, walkFrames.Length);
        }
        else
        {
            walkPhase = 0f;
            if (idleSprite != null)
                playerArt.sprite = idleSprite;
        }
    }

    [Header("Running")]
    [Tooltip("Maximum horizontal world speed.")]
    [SerializeField, Min(0f)] private float moveSpeed = 7.5f;
    [SerializeField, Min(0f)] private float groundAcceleration = 38f;
    [SerializeField, Min(0f)] private float airAcceleration = 12f;
    [SerializeField, Min(0f)] private float flatGroundBraking = 13f;

    [Header("Jumping")]
    [SerializeField, Min(0f)] private float jumpSpeed = 15f;
    [SerializeField, Min(0f)] private float maxFallSpeed = 22f;
    [Tooltip("A jump still works this long after running off a ledge.")]
    [SerializeField, Min(0f)] private float coyoteSeconds = 0.1f;
    [Tooltip("A jump pressed this long before landing still happens on landing.")]
    [SerializeField, Min(0f)] private float jumpBufferSeconds = 0.12f;
    [Tooltip("How upward a contact must face to count as ground.")]
    [SerializeField, Range(0f, 1f)] private float minimumGroundNormal = 0.45f;

    [Header("Sound Effects")]
    [SerializeField] private AudioClip jumpSound;
    [SerializeField, Range(0f, 1f)] private float jumpVolume = .45f;

    private AudioSource jumpAudio;
    private bool jumpAudioPaused;
    private readonly ContactPoint2D[] contacts = new ContactPoint2D[24];
    private Rigidbody2D body;
    private float steer;
    private MobileControls mobileControls;
    private float jumpRequestedUntil = float.NegativeInfinity;
    private float groundedUntil = float.NegativeInfinity;
    private float normalGravityScale;
    private Vector2 lastSupportVelocity;
    private float slowUntil;
    private float slowMultiplier = 1f;

    public void ApplySlow(float multiplier, float duration)
    {
        if (!Active || duration <= 0f)
            return;

        slowMultiplier = Time.time < slowUntil
            ? Mathf.Min(slowMultiplier, Mathf.Clamp(multiplier, 0.1f, 1f))
            : Mathf.Clamp(multiplier, 0.1f, 1f);
        slowUntil = Mathf.Max(slowUntil, Time.time + duration);
    }

    public bool IsGrounded { get; private set; }
    public event System.Action Jumped;

    private bool Active =>
        GameManager.Instance == null || GameManager.Instance.CanPlayerMove;

    protected virtual void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        normalGravityScale = body.gravityScale;

        mobileControls = GetComponent<MobileControls>();

        if (jumpSound != null)
        {
            // A separate 2D source keeps jump feedback consistent through
            // camera zooms without interrupting music or other effects.
            var soundObject = new GameObject("Jump Audio");
            soundObject.transform.SetParent(transform, false);
            jumpAudio = soundObject.AddComponent<AudioSource>();
            jumpAudio.playOnAwake = false;
            jumpAudio.loop = false;
            jumpAudio.spatialBlend = 0f;
            jumpAudio.dopplerLevel = 0f;
        }
    }

    protected virtual void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (!Active)
        {
            ClearInput();
            return;
        }

        steer = 0f;
        if (keyboard != null)
        {
            steer = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f)
              - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f);

            if (keyboard.spaceKey.wasPressedThisFrame)
            {
                jumpRequestedUntil = Time.time + jumpBufferSeconds;
            }
        }
        // Mobile controls are only used on WebGL builds, so they don't interfere with desktop input.
#if UNITY_WEBGL && !UNITY_EDITOR
        if (mobileControls != null &&
            Mathf.Abs(mobileControls.Horizontal) > 0.01f)
        {
            steer = mobileControls.Horizontal;
        }
#endif
    }

    protected virtual void FixedUpdate()
    {
        if (!body.simulated)
        {
            ClearInput();
            IsGrounded = false;
            groundedUntil = float.NegativeInfinity;
            return;
        }

        if (!Active)
        {
            body.gravityScale = 0f;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            IsGrounded = false;
            groundedUntil = float.NegativeInfinity;
            return;
        }

        body.gravityScale = normalGravityScale;

        Vector2 groundNormal = Vector2.up;
        Vector2 supportVelocity = Vector2.zero;
        SurfaceEffector2D groundBelt = null;
        bool grounded = FindGround(
            ref groundNormal,
            ref supportVelocity,
            ref groundBelt
        );
        IsGrounded = grounded;

        if (grounded)
        {
            groundedUntil = Time.time + coyoteSeconds;
            lastSupportVelocity = supportVelocity;
        }

        Vector2 tangent = new Vector2(groundNormal.y, -groundNormal.x);
        bool onBelt = grounded && groundBelt != null;

        if (onBelt)
        {
            DriveAlongBelt(tangent, supportVelocity, groundBelt);
        }
        else
        {
            Vector2 direction = grounded ? tangent : Vector2.right;
            float acceleration = grounded ? groundAcceleration : airAcceleration;
            body.AddForce(direction * (steer * acceleration * body.mass));
        }

        // Brake relative to the supporting body. Do not cancel belt motion,
        // downhill acceleration, or a lift's vertical carrying velocity.
        if (grounded && !onBelt && Mathf.Abs(groundNormal.x) < 0.08f &&
            Mathf.Abs(steer) < 0.01f)
        {
            Vector2 velocity = body.linearVelocity;
            velocity.x = Mathf.MoveTowards(
                velocity.x,
                supportVelocity.x,
                flatGroundBraking * Time.fixedDeltaTime
            );
            body.linearVelocity = velocity;
            body.angularVelocity = Mathf.MoveTowards(
                body.angularVelocity,
                0f,
                flatGroundBraking * 50f * Time.fixedDeltaTime
            );
        }

        if (Time.time <= jumpRequestedUntil && Time.time <= groundedUntil)
        {
            Vector2 velocity = body.linearVelocity;
            velocity.y = jumpSpeed + lastSupportVelocity.y;
            body.linearVelocity = velocity;
            jumpRequestedUntil = float.NegativeInfinity;
            groundedUntil = float.NegativeInfinity;
            IsGrounded = false;
            if (jumpAudio != null) jumpAudio.PlayOneShot(jumpSound, jumpVolume);
            Jumped?.Invoke();
        }

        Vector2 limited = body.linearVelocity;
        float speedLimit = moveSpeed * (Time.time < slowUntil ? slowMultiplier : 1f);
        limited.x = Mathf.Clamp(limited.x, -speedLimit, speedLimit);
        limited.y = Mathf.Max(limited.y, -maxFallSpeed);
        body.linearVelocity = limited;
    }

    private bool FindGround(
        ref Vector2 bestNormal,
        ref Vector2 supportVelocity,
        ref SurfaceEffector2D groundBelt)
    {
        bool grounded = false;
        int count = body.GetContacts(contacts);

        for (int i = 0; i < count; i++)
        {
            ContactPoint2D contact = contacts[i];
            if (contact.normal.y <= minimumGroundNormal ||
                (grounded && contact.normal.y <= bestNormal.y))
            {
                continue;
            }

            Collider2D surface = contact.collider;
            if (surface != null && surface.attachedRigidbody == body)
            {
                surface = contact.otherCollider;
            }

            Rigidbody2D support = surface != null ? surface.attachedRigidbody : null;
            Vector2 velocity = support != null && support != body
                ? support.GetPointVelocity(contact.point)
                : Vector2.zero;

            // Uphill travel has positive world Y while still on the slope.
            // Only velocity away from the surface means the player took off.
            if (Vector2.Dot(body.linearVelocity - velocity, contact.normal) > 0.3f)
            {
                continue;
            }

            bestNormal = contact.normal;
            supportVelocity = velocity;
            groundBelt = surface != null
                ? surface.GetComponent<SurfaceEffector2D>()
                : null;
            grounded = true;
        }

        return grounded;
    }

    private void DriveAlongBelt(
        Vector2 tangent,
        Vector2 supportVelocity,
        SurfaceEffector2D groundBelt)
    {
        Vector2 velocity = body.linearVelocity;
        float along = Vector2.Dot(velocity - supportVelocity, tangent);
        Vector2 beltVelocity = (Vector2)groundBelt.transform.right * groundBelt.speed;
        float target = Vector2.Dot(beltVelocity, tangent) + steer * moveSpeed;
        float acceleration = Mathf.Abs(steer) > 0.01f ? groundAcceleration : 12f;
        float driven = Mathf.MoveTowards(
            along,
            target,
            acceleration * Time.fixedDeltaTime
        );

        // Change only tangent velocity, preserving gravity/contact response and
        // vertical lift velocity. Jumping remains under player control.
        body.linearVelocity = velocity + tangent * (driven - along);
    }

    private void ClearInput()
    {
        steer = 0f;
        jumpRequestedUntil = float.NegativeInfinity;
    }

    private void UpdateJumpAudioPause()
    {
        if (jumpAudio == null) return;
        bool paused = Time.timeScale == 0f;
        if (paused == jumpAudioPaused) return;
        if (paused) jumpAudio.Pause(); else jumpAudio.UnPause();
        jumpAudioPaused = paused;
    }

    protected virtual void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            ClearInput();
        }
    }

    // Called by MobileControls when the player taps the screen to jump.
    public void RequestJump()
    {
        if (!Active)
            return;

        jumpRequestedUntil = Time.time + jumpBufferSeconds;
    }
}
