using UnityEngine;

/// <summary>
/// Something a dying unit loses: it drops to the floor, bounces a little and comes to rest on its flat side.
/// Visual only, moved by DeathLook.
/// </summary>
public class FallingItem
{
    private const float Gravity = 13f; // units are drawn 1.44x larger than life
    private const float TipOver = 900f; // degrees per second squared, an item standing on one end falls over
    private const float TurnInAir = 260f; // degrees per second, for an item that lands top up

    private readonly Transform item;
    private readonly Vector3 center, thinAxis, longAxis; // middle, thinnest and longest direction in item space
    private readonly float halfThickness, halfLength; // meters
    private readonly bool topUp; // rests with the thin axis pointing up, otherwise on the nearer side

    private Vector3 position, velocity, spin; // of the middle, spin in degrees per second
    private Quaternion rotation;
    private float tipSpeed; // degrees per second
    private bool tracked, landed;

    public FallingItem(Transform item, Vector3 center, Vector3 thinAxis, Vector3 longAxis, float halfThickness, float halfLength, bool topUp)
    {
        this.item = item;
        this.center = center;
        this.thinAxis = thinAxis;
        this.longAxis = longAxis;
        this.halfThickness = halfThickness;
        this.halfLength = halfLength;
        this.topUp = topUp;
    }

    public void Begin()
    {
        tracked = landed = false;
        velocity = Vector3.zero;
    }

    /// <summary>Remember how fast the item is carried along while it is still held.</summary>
    public void Follow(float dt)
    {
        Vector3 now = item.TransformPoint(center);
        if (tracked) velocity = Vector3.ClampMagnitude((now - position) / dt, 2.5f);
        position = now;
        tracked = true;
    }

    public void Release(Vector3 throwVelocity, Vector3 throwSpin)
    {
        position = item.TransformPoint(center);
        rotation = item.rotation;
        velocity = Vector3.ClampMagnitude(velocity, 0.3f) + throwVelocity;
        spin = throwSpin;
        tipSpeed = topUp ? TurnInAir : 0f;
    }

    public void Fall(float dt, float ground)
    {
        velocity.y -= Gravity * dt;
        position += velocity * dt;
        rotation = Quaternion.Euler(spin * dt) * rotation;

        if (landed) tipSpeed += TipOver * dt;
        if (tipSpeed > 0f)
        {
            Vector3 thin = rotation * thinAxis;
            Quaternion flat = Quaternion.FromToRotation(thin, topUp || thin.y >= 0f ? Vector3.up : Vector3.down) * rotation;
            rotation = Quaternion.RotateTowards(rotation, flat, tipSpeed * dt);
        }

        float floor = ground + halfThickness + 0.01f + Mathf.Abs((rotation * longAxis).y) * halfLength; // the lower end touches first
        if (position.y < floor)
        {
            position.y = floor;
            velocity = new Vector3(velocity.x * 0.35f, velocity.y < -1.5f ? velocity.y * -0.25f : 0f, velocity.z * 0.35f);
            spin *= 0.3f;
            if (!landed && !topUp) tipSpeed = 90f;
            landed = true;
        }

        item.rotation = rotation;
        item.position += position - item.TransformPoint(center);
    }
}
