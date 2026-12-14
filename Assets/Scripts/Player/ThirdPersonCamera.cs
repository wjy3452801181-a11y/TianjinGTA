using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace TianjinGTA
{
    /// <summary>
    /// 第三人称相机：鼠标环绕 + 驾驶态自动回正 + 防穿墙碰撞 + 高速动态 FOV + 撞击镜头震动 + URP 后处理开启。
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public Transform Target;
        public float Distance = 7.5f;
        public float Height = 2.6f;
        public float Sensitivity = 3.2f;
        public float SmoothTime = 0.10f;
        public float BaseFov = 62f;
        public float MaxSpeedFov = 76f;
        public bool LockCursor = true;

        private Camera _cam;
        private CarController _targetCar;
        private float _yaw;
        private float _pitch = 14f;
        private Vector3 _smoothPos;
        private Vector3 _smoothVelocity;
        private bool _inVehicle;
        private float _manualOrbitTimer;
        private float _shakeIntensity;
        private float _currentFov = 62f;
        private readonly RaycastHit[] _camHits = new RaycastHit[8];

        private void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam != null)
            {
                _currentFov = BaseFov;
                _cam.fieldOfView = BaseFov;
                var uacd = _cam.GetUniversalAdditionalCameraData();
                if (uacd != null) uacd.renderPostProcessing = true;
            }
        }

        private void Start()
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            if (_cam != null)
            {
                var uacd = _cam.GetUniversalAdditionalCameraData();
                if (uacd != null) uacd.renderPostProcessing = true;
            }

            if (Target != null)
            {
                _yaw = Target.eulerAngles.y;
                _smoothPos = Target.position + Vector3.up * Height - Target.forward * Distance;
            }
            if (LockCursor && Application.isPlaying && !Application.isBatchMode)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        public void SetTarget(Transform t, bool inVehicle)
        {
            bool enteringCar = inVehicle && (!_inVehicle || Target != t);
            Target = t;
            _inVehicle = inVehicle;
            _targetCar = (inVehicle && t != null) ? t.GetComponent<CarController>() : null;
            if (enteringCar && t != null)
            {
                _yaw = t.eulerAngles.y;
                _manualOrbitTimer = 0f;
            }
        }

        public void AddShake(float intensity)
        {
            _shakeIntensity = Mathf.Clamp(Mathf.Max(_shakeIntensity, intensity), 0f, 1.4f);
        }

        private void LateUpdate()
        {
            if (Target == null) return;

            if (Application.isPlaying && Input.GetKeyDown(KeyCode.Escape))
            {
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = locked;
            }

            float mx = Input.GetAxisRaw("Mouse X");
            float my = Input.GetAxisRaw("Mouse Y");
            if (Mathf.Abs(mx) > 0.02f || Mathf.Abs(my) > 0.02f)
            {
                _yaw += mx * Sensitivity;
                _pitch = Mathf.Clamp(_pitch - my * Sensitivity, -12f, 62f);
                _manualOrbitTimer = 1.6f;
            }
            else if (_manualOrbitTimer > 0f)
            {
                _manualOrbitTimer -= Time.deltaTime;
            }

            if (_inVehicle && _manualOrbitTimer <= 0f)
            {
                _yaw = Mathf.LerpAngle(_yaw, Target.eulerAngles.y, Time.deltaTime * 3.0f);
            }

            // 高速动态视场角拉伸
            float desiredFov = BaseFov;
            float speedRatio = 0f;
            if (_inVehicle && _targetCar != null)
            {
                speedRatio = Mathf.Clamp01(_targetCar.SpeedKmh / 145f);
                desiredFov = Mathf.Lerp(BaseFov, MaxSpeedFov, speedRatio * speedRatio * 0.65f + speedRatio * 0.35f);
            }
            _currentFov = Mathf.Lerp(_currentFov, desiredFov, Time.deltaTime * 5.5f);
            if (_cam != null) _cam.fieldOfView = _currentFov;

            float dynDist = Distance + speedRatio * 0.85f;
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 focus = Target.position + Vector3.up * (_inVehicle ? 1.3f : 1.5f);
            Vector3 desired = focus - rot * Vector3.forward * dynDist + Vector3.up * (Height * 0.55f);

            // 防穿墙：如果焦点到理想机位之间有建筑遮挡，把镜头拉近到障碍物前
            Vector3 castVec = desired - focus;
            float castDist = castVec.magnitude;
            if (castDist > 0.5f)
            {
                Vector3 castDir = castVec / castDist;
                int hitCount = Physics.SphereCastNonAlloc(focus, 0.25f, castDir, _camHits, castDist);
                float nearest = castDist;
                for (int i = 0; i < hitCount; i++)
                {
                    var col = _camHits[i].collider;
                    if (col == null) continue;
                    if (col.transform.IsChildOf(Target)) continue;
                    if (col.GetComponentInParent<CarController>() != null) continue;
                    if (col.GetComponentInParent<PlayerController>() != null) continue;
                    if (_camHits[i].distance < nearest) nearest = _camHits[i].distance;
                }
                if (nearest < castDist)
                    desired = focus + castDir * Mathf.Max(1.4f, nearest - 0.15f);
            }

            _smoothPos = Vector3.SmoothDamp(_smoothPos, desired, ref _smoothVelocity, SmoothTime);

            Vector3 shakeOffset = Vector3.zero;
            if (_shakeIntensity > 0.001f)
            {
                float t = Time.time * 42f;
                shakeOffset = (transform.right * Mathf.Sin(t * 1.13f) + transform.up * Mathf.Cos(t * 1.47f)) * (_shakeIntensity * 0.28f);
                _shakeIntensity = Mathf.MoveTowards(_shakeIntensity, 0f, Time.deltaTime * 2.4f);
            }

            transform.position = _smoothPos + shakeOffset;
            Vector3 look = (focus + shakeOffset * 0.35f) - transform.position;
            if (look.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        }

        private void OnDestroy()
        {
            if (LockCursor)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }
    }
}
