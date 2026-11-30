using UnityEngine;
using UnityEngine.InputSystem;

// First person controller: WASD to move, Shift to run, mouse to look around.
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    [Header("References")]
    public Transform cameraTransform;
    public InlandWater water;

    [Header("Movement")]
    public float walkSpeed = 3f;
    public float runSpeed = 6f;
    public float gravity = -9.81f;

    [Header("Look")]
    public float mouseSensitivity = 0.1f;
    public float maxLookAngle = 80f;

    private CharacterController controller;
    private float verticalVelocity;
    private float cameraPitch;

    void Start()
    {
        controller = GetComponent<CharacterController>();
        EnsureAboveTerrain(water != null ? water.terrain : Terrain.activeTerrain);

        // Use the camera that is a child of the player if none is set
        if (cameraTransform == null)
            cameraTransform = GetComponentInChildren<Camera>().transform;

        // Hide and lock the mouse cursor to the middle of the screen
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    public void EnsureAboveTerrain(Terrain terrain)
    {
        if (terrain == null || terrain.terrainData == null)
            return;

        Vector3 position = transform.position;
        Vector3 terrainOrigin = terrain.GetPosition();
        Vector3 terrainSize = terrain.terrainData.size;
        Vector3 local = position - terrainOrigin;
        if (local.x < 0f || local.x > terrainSize.x || local.z < 0f || local.z > terrainSize.z)
            return;

        var capsule = GetComponent<CharacterController>();
        float groundHeight = terrainOrigin.y + terrain.SampleHeight(position);
        float capsuleCenter = transform.TransformVector(capsule.center).y;
        float capsuleClearance = (capsule.height * 0.5f + capsule.skinWidth) * Mathf.Abs(transform.lossyScale.y);
        float minimumHeight = groundHeight + capsuleClearance - capsuleCenter;
        if (position.y < minimumHeight)
        {
            position.y = minimumHeight;
            transform.position = position;
        }
    }

    void Update()
    {
        Look();
        Move();

        // Escape releases the mouse (useful while testing in the editor)
        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    void Look()
    {
        Vector2 mouseDelta = Mouse.current.delta.ReadValue() * mouseSensitivity;

        // Left/right: rotate the whole player
        transform.Rotate(Vector3.up * mouseDelta.x);

        // Up/down: tilt only the camera, and limit how far it can tilt
        cameraPitch -= mouseDelta.y;
        cameraPitch = Mathf.Clamp(cameraPitch, -maxLookAngle, maxLookAngle);
        cameraTransform.localRotation = Quaternion.Euler(cameraPitch, 0f, 0f);
    }

    void Move()
    {
        Keyboard kb = Keyboard.current;

        float x = 0f;
        float z = 0f;
        if (kb.aKey.isPressed) x -= 1f;
        if (kb.dKey.isPressed) x += 1f;
        if (kb.sKey.isPressed) z -= 1f;
        if (kb.wKey.isPressed) z += 1f;

        Vector3 move = transform.right * x + transform.forward * z;
        if (move.sqrMagnitude > 1f) move.Normalize(); // same speed diagonally

        float speed = kb.leftShiftKey.isPressed ? runSpeed : walkSpeed;
        Vector3 displacement = move * (speed * Time.deltaTime);
        if (water == null || water.AllowsMovement(transform.position, transform.position + displacement))
            controller.Move(displacement);

        // Gravity, so the player follows the terrain down slopes
        if (controller.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;
        controller.Move(Vector3.up * (verticalVelocity * Time.deltaTime));
    }
}
