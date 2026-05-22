using UnityEngine;

public class CameraMove : MonoBehaviour
{
    public float hMoveSpeed = 20f;
    public float vMoveSpeed = 5f;
    public float lookSpeed = 2f;

    float yaw = 0f;
    float pitch = 0f;

    void Start()
    {
        Cursor.lockState = CursorLockMode.Locked; // hide and lock cursor
        Cursor.visible = false;
    }

    void Update()
    {
        Vector3 camPos = transform.position;
        Vector3 up = camPos.normalized;
        // mouse look
        yaw += Input.GetAxis("Mouse X") * lookSpeed;
        pitch += Input.GetAxis("Mouse Y") * lookSpeed;
        pitch = Mathf.Clamp(pitch, -89f, 89f);

        Vector3 right = Vector3.Cross(Vector3.up, up);
        if (right == Vector3.zero)
            right = Vector3.right;
        right = Vector3.Cross(up, Vector3.Cross(right, up)).normalized;

        // forward vector based on yaw/pitch relative to up and right
        Quaternion rotationAroundUp = Quaternion.AngleAxis(yaw, up);
        Quaternion rotationAroundRight = Quaternion.AngleAxis(pitch, right);

        // start from horizon (tangent) instead of toward planet center, so we can look above horizon
        Vector3 forwardHorizon = Vector3.Cross(up, right).normalized;
        Vector3 forward = rotationAroundUp * rotationAroundRight * forwardHorizon;

        // set camera rotation
        transform.rotation = Quaternion.LookRotation(forward, up);

        float verticalMove = 0f;
        //if (Input.GetKey(KeyCode.LeftControl)) verticalMove -= vMoveSpeed / hMoveSpeed;

        // movement
        Vector3 input = new Vector3(Input.GetAxis("Horizontal"), verticalMove, Input.GetAxis("Vertical"));
        Vector3 move = transform.TransformDirection(input) * hMoveSpeed * Time.deltaTime;
        if (Input.GetKey(KeyCode.LeftShift)) move *= 10;
        transform.position += move;
    }
}
