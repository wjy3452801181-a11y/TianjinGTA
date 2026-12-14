using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 玩家：步行 + 上/下车与当街抢车（F 键）+ 鼠标视角 + 撞击镜头震动/音效/犯罪联动。
    /// </summary>
    public class PlayerController : MonoBehaviour
    {
        public static PlayerController Instance { get; private set; }

        public Camera Cam;
        public float WalkSpeed = 4.8f;
        public float RunSpeed = 8.5f;
        public float EnterExitRange = 5.2f;

        private CharacterController _cc;
        private CarController _vehicle;
        private GameObject _bodyVisual;
        private float _verticalVel;
        private float _crimeCooldown;
        private static Material s_jacketMat;

        private CharacterController CC()
        {
            if (_cc == null)
            {
                _cc = GetComponent<CharacterController>();
                if (_cc == null) _cc = gameObject.AddComponent<CharacterController>();
                _cc.height = 1.8f;
                _cc.radius = 0.35f;
                _cc.center = new Vector3(0f, 0.9f, 0f);
            }
            return _cc;
        }

        private GameObject EnsureVisual()
        {
            if (_bodyVisual != null) return _bodyVisual;
            var existing = transform.Find("BodyVisual");
            if (existing != null)
            {
                _bodyVisual = existing.gameObject;
                return _bodyVisual;
            }
            _bodyVisual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            _bodyVisual.name = "BodyVisual";
            _bodyVisual.transform.SetParent(transform, false);
            _bodyVisual.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            _bodyVisual.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            var col = _bodyVisual.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var mr = _bodyVisual.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (s_jacketMat == null)
                    s_jacketMat = MaterialHelper.CreateLitMaterial("PlayerJacket", new Color(0.20f, 0.45f, 0.78f), 0.2f);
                mr.sharedMaterial = s_jacketMat;
            }
            return _bodyVisual;
        }

        private void Awake()
        {
            Instance = this;
            CC().enabled = _vehicle == null;
            EnsureVisual().SetActive(_vehicle == null);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_vehicle != null)
                _vehicle.OnCarCollision -= HandleVehicleCollision;
        }

        public CarController Vehicle => _vehicle;

        private void Update()
        {
            if (_crimeCooldown > 0f) _crimeCooldown -= Time.deltaTime;
            if (_vehicle != null) DriveVehicle();
            else Walk();
            HandleEnterExit();
        }

        // ── 步行 ────────────────────────────────────────────────
        private void Walk()
        {
            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            Vector3 dir = (transform.right * h + transform.forward * v);
            if (dir.sqrMagnitude > 1f) dir.Normalize();
            float speed = Input.GetKey(KeyCode.LeftShift) ? RunSpeed : WalkSpeed;

            if (Cam != null)
            {
                Vector3 f = Cam.transform.forward; f.y = 0f; f.Normalize();
                Vector3 r = Cam.transform.right; r.y = 0f; r.Normalize();
                dir = (r * h + f * v);
                if (dir.sqrMagnitude > 1f) dir.Normalize();
            }

            if (CC().isGrounded && _verticalVel < 0f) _verticalVel = -2f;
            _verticalVel += Physics.gravity.y * Time.deltaTime;

            Vector3 motion = dir * speed + Vector3.up * _verticalVel;
            CC().Move(motion * Time.deltaTime);

            if (dir.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), Time.deltaTime * 12f);
        }

        // ── 开车 ────────────────────────────────────────────────
        private void DriveVehicle()
        {
            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            bool brake = Input.GetKey(KeyCode.Space);
            bool handbrake = Input.GetKey(KeyCode.LeftShift);

            float steer = Mathf.Abs(h) >= 0.04f
                ? h
                : Mathf.MoveTowards(_vehicle.Steer, 0f, Time.deltaTime * 5.5f);

            float throttle = v;
            if (v < -0.05f && _vehicle.SignedForwardSpeed > 1.2f)
            {
                throttle = 0f;
                brake = true;
            }

            _vehicle.SetInput(throttle, steer, brake, handbrake);
        }

        // ── 上下车与当街抢车 ────────────────────────────────────
        private void HandleEnterExit()
        {
            if (_vehicle != null)
            {
                if (Input.GetKeyDown(KeyCode.F)) ExitVehicle();
                return;
            }

            if (!Input.GetKeyDown(KeyCode.F)) return;

            CarController best = FindNearestStealableCar(EnterExitRange);
            if (best != null) EnterVehicle(best);
        }

        public CarController FindNearestStealableCar(float maxRange)
        {
            CarController best = null;
            float bestDist = maxRange;
            var all = CarController.All;
            for (int i = 0; i < all.Count; i++)
            {
                var c = all[i];
                if (c == null || c.IsWrecked) continue;
                if (c.GetComponent<PoliceCarAI>() != null) continue;
                if (c.name.StartsWith("Blockade_")) continue;
                float d = Vector3.Distance(c.transform.position, transform.position);
                if (d < bestDist) { bestDist = d; best = c; }
            }
            return best;
        }

        public void EnterVehicle(CarController car)
        {
            if (car == null) return;
            if (_vehicle != null)
            {
                _vehicle.OnCarCollision -= HandleVehicleCollision;
                var oldVfx = _vehicle.GetComponentInChildren<VehicleVFX>();
                if (oldVfx != null) oldVfx.SetPlayerDriven(false);
            }

            // 若该车为行驶中的天津市民社会车辆（出租车/网约车/SUV/面包车），执行抢车接管
            bool wasCivilianTraffic = car.GetComponent<TrafficCarAI>() != null;
            if (wasCivilianTraffic)
            {
                if (TrafficManager.Instance != null)
                    TrafficManager.Instance.ReleaseToPlayer(car);
                else
                    Destroy(car.GetComponent<TrafficCarAI>());

                ProceduralAudioSystem.Instance?.PlayChime(AudioChimeKind.CarJack);

                // 当着附近警车的面抢车会上报通缉热度
                if (WantedSystem.Instance != null && IsPoliceWitnessNearby(car.transform.position, 68f))
                    WantedSystem.Instance.ReportCrime(14f, car.transform.position);
            }

            _vehicle = car;
            _vehicle.OnCarCollision += HandleVehicleCollision;

            if (Application.isPlaying)
            {
                var vfx = VehicleVFX.EnsureAttached(car);
                if (vfx != null) vfx.SetPlayerDriven(true);
            }

            car.transform.SetParent(null, true);
            transform.SetParent(car.transform, true);
            CC().enabled = false;
            EnsureVisual().SetActive(false);

            transform.localPosition = new Vector3(0f, 1.1f, 0.2f);
            transform.localRotation = Quaternion.identity;
            var tpc = Cam != null ? Cam.GetComponent<ThirdPersonCamera>() : null;
            if (tpc != null) tpc.SetTarget(car.transform, true);
        }

        public void ExitVehicle()
        {
            if (_vehicle == null) return;

            _vehicle.OnCarCollision -= HandleVehicleCollision;
            var vfx = _vehicle.GetComponentInChildren<VehicleVFX>();
            if (vfx != null) vfx.SetPlayerDriven(false);

            _vehicle.SetInput(0f, 0f, true);

            Vector3 exitPos = _vehicle.transform.position + _vehicle.transform.right * 2.2f + _vehicle.transform.forward * 0.4f;
            if (Physics.Raycast(exitPos + Vector3.up * 2f, Vector3.down, out var hit, 6f))
                exitPos = hit.point;

            transform.SetParent(null, true);
            transform.position = exitPos + Vector3.up * 0.1f;
            _verticalVel = 0f;
            CC().enabled = true;
            EnsureVisual().SetActive(true);
            _vehicle = null;

            var tpc = Cam != null ? Cam.GetComponent<ThirdPersonCamera>() : null;
            if (tpc != null) tpc.SetTarget(transform, false);
        }

        private static bool IsPoliceWitnessNearby(Vector3 pos, float radius)
        {
            float rSq = radius * radius;
            var police = PoliceCarAI.Active;
            for (int i = 0; i < police.Count; i++)
            {
                if (police[i] != null && (police[i].transform.position - pos).sqrMagnitude < rSq)
                    return true;
            }
            return false;
        }

        // ── 撞击反馈与犯罪上报 ──────────────────────────────────
        private void HandleVehicleCollision(Collision collision)
        {
            if (_vehicle == null) return;

            float impact = collision.relativeVelocity.magnitude;
            if (impact > 7.5f)
            {
                float norm = Mathf.Clamp01((impact - 7.5f) / 24f);
                var tpc = Cam != null ? Cam.GetComponent<ThirdPersonCamera>() : null;
                if (tpc != null) tpc.AddShake(0.25f + norm * 0.85f);
                ProceduralAudioSystem.Instance?.PlayCrash(0.28f + norm * 0.72f);
            }

            if (_crimeCooldown > 0f) return;
            var otherCar = collision.collider.GetComponentInParent<CarController>();
            if (otherCar != null && otherCar != _vehicle)
            {
                if (otherCar.GetComponent<PoliceCarAI>() != null && impact > 5f && WantedSystem.Instance != null)
                {
                    _crimeCooldown = 0.8f;
                    WantedSystem.Instance.ReportCrime(18f, _vehicle.transform.position);
                }
                else if (otherCar.GetComponent<TrafficCarAI>() != null && impact > 13.5f && WantedSystem.Instance != null)
                {
                    _crimeCooldown = 1.0f;
                    WantedSystem.Instance.ReportCrime(9f, _vehicle.transform.position);
                }
            }
        }
    }
}
