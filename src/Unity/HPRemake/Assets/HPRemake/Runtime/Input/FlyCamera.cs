using UnityEngine;

namespace HPRemake.Controls
{
    /// <summary>
    /// Free-fly camera for the level browser (keyboard + mouse: WASD/arrows, E/Q up/down, hold right mouse to look,
    /// Shift faster; gamepad: left stick move, right stick look, triggers up/down, R1/L3 faster).
    /// </summary>
    public sealed class FlyCamera : MonoBehaviour
    {
        public BrowserInput Input;
        /// <summary>Metres per second (UE1 walking is ~200 UU/s = 4 m/s).</summary>
        public float Speed = 6f;
        public float BoostFactor = 4f;
        public float MouseSensitivity = 0.12f;
        /// <summary>Degrees per second at full stick deflection.</summary>
        public float StickSensitivity = 140f;
        /// <summary>When false the camera ignores input (e.g. while a UI field has focus or the UI owns the stick).</summary>
        public bool InputEnabled = true;

        float _yaw, _pitch;

        void OnEnable() => SyncAngles();

        public void SyncAngles()
        {
            var e = transform.rotation.eulerAngles;
            _yaw = e.y;
            _pitch = e.x > 180 ? e.x - 360 : e.x;
        }

        public void Teleport(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            SyncAngles();
        }

        void Update()
        {
            if (Input == null || !InputEnabled) return;
            float dt = Time.unscaledDeltaTime;
            Vector2 look = Vector2.zero;
            if (Input.LookHold.IsPressed()) look += Input.MouseLook.ReadValue<Vector2>() * MouseSensitivity;
            look += Input.StickLook.ReadValue<Vector2>() * StickSensitivity * dt;
            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);
            transform.rotation = Quaternion.Euler(_pitch, _yaw, 0);

            var mv = Input.Move.ReadValue<Vector2>();
            float up = Input.Elevate.ReadValue<float>();
            float speed = Speed * (Input.Boost.IsPressed() ? BoostFactor : 1f);
            var d = transform.forward * mv.y + transform.right * mv.x + Vector3.up * up;
            transform.position += d * (speed * dt);
        }
    }
}
