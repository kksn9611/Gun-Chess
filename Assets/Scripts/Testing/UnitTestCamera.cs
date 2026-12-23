using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Orbit camera of the UnitTest scene, plus off-screen shots for the CLI.
/// </summary>
[RequireComponent(typeof(Camera))]
public class UnitTestCamera : MonoBehaviour
{
    [SerializeField] private Canvas barsCanvas;          // hidden in close-up shots
    [SerializeField] private float orbitSpeed = 0.25f;   // degrees per pixel
    [SerializeField] private float zoomStep = 0.12f;     // distance ratio per wheel notch
    [SerializeField] private float focusDistance = 7f;

    private const float FocusHeight = 1.2f; // look at the chest, not the feet

    private Camera cam;
    private Vector3 pivot;
    private float yaw, pitch, distance;
    private (Vector3 pivot, float yaw, float pitch, float distance) boardView; // scene pose

    private void Awake()
    {
        cam = GetComponent<Camera>();

        // Orbit around the point of the board the scene camera looks at
        new Plane(Vector3.up, Vector3.zero).Raycast(new Ray(transform.position, transform.forward), out distance);
        pivot = transform.position + transform.forward * distance;
        yaw   = transform.eulerAngles.y;
        pitch = transform.eulerAngles.x;
        boardView = (pivot, yaw, pitch, distance);
    }

    // Views //

    public void ShowBoard()
    {
        (pivot, yaw, pitch, distance) = boardView;
        ApplyPose();
    }

    /// <summary>Close-up of a unit. angle 0 = its front, 180 = its back.</summary>
    public void Focus(Transform unit, float angle = 0f)
    {
        pivot    = unit.position + Vector3.up * FocusHeight;
        yaw      = unit.eulerAngles.y + 180f + angle;
        pitch    = 12f;
        distance = focusDistance;
        ApplyPose();
    }

    private void ApplyPose()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * distance, rotation);
    }

    // Input //

    /// <summary>Right drag = orbit, middle drag = pan, wheel = zoom. Called by the panel while the pointer is on the board.</summary>
    public void HandleMouse(Mouse mouse)
    {
        Vector2 delta = mouse.delta.ReadValue();
        float wheel = mouse.scroll.ReadValue().y;

        if (mouse.rightButton.isPressed)
        {
            yaw  += delta.x * orbitSpeed;
            pitch = Mathf.Clamp(pitch - delta.y * orbitSpeed, 2f, 89f);
        }
        else if (mouse.middleButton.isPressed)
        {
            float unitsPerPixel = 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
            pivot -= (transform.right * delta.x + transform.up * delta.y) * unitsPerPixel;
        }
        else if (wheel != 0f) distance = Mathf.Clamp(distance * (1f - Mathf.Sign(wheel) * zoomStep), 2f, 80f);
        else return;

        ApplyPose();
    }

    // Capture //

    /// <summary>Render the current view (or a close-up of a unit) to a PNG. Works without a visible Game view.</summary>
    public byte[] Capture(Transform closeUp = null, float angle = 0f)
    {
        var view = (pivot, yaw, pitch, distance);
        if (closeUp != null) Focus(closeUp, angle);
        barsCanvas.enabled = closeUp == null;

        // Same size as the screen: the HP/MP bars were laid out for it
        int width = cam.pixelWidth, height = cam.pixelHeight;
        RenderTexture target = RenderTexture.GetTemporary(width, height, 24);
        RenderTexture previous = RenderTexture.active;
        Texture2D image = new Texture2D(width, height, TextureFormat.RGB24, false);
        try
        {
            cam.targetTexture = target;
            cam.Render();
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            return image.EncodeToPNG();
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Destroy(image);
            barsCanvas.enabled = true;
            (pivot, yaw, pitch, distance) = view;
            ApplyPose();
        }
    }
}
