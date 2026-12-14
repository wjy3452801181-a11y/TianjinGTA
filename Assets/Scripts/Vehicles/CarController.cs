using System;
using UnityEngine;

namespace TianjinGTA
{
    /// <summary>
    /// 自研 4 轮射线悬架街机车辆物理 + 耐久度与碰撞车损系统。
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class CarController : MonoBehaviour
    {
        public static readonly System.Collections.Generic.List<CarController> All =
            new System.Collections.Generic.List<CarController>(64);

        [Header("车型与耐久")]
        public string DisplayName = "改装街跑";
        public VehicleKind Archetype = VehicleKind.PlayerSport;
        public float MaxHealth = 130f;
        public float Health = 130f;

        [Header("动力与操控")]
        public float MaxSpeed = 44f;
        public float ReverseSpeed = 13f;
        public float EnginePower = 16800f;
        public float BrakePower = 24000f;
        public float SteeringRate = 2.25f;
        public float Grip = 9.5f;
        public float HandbrakeGrip = 1.6f;
        public float Drag = 0.00055f;

        [Header("四轮射线悬架")]
        public float WheelRadius = 0.36f;
        public float RestLength = 0.34f;
        public float SpringStiffness = 26000f;
        public float SpringDamper = 3800f;
        public float AntiRollStiffness = 9000f;

        [Header("车身视觉响应")]
        public float BodyRoll = 3.8f;
        public float BodyPitch = 2.6f;

        [Header("车轮（视觉）")]
        public Transform[] Wheels;
        public WheelSpinner[] WheelSpinners;

        [Header("输入状态")]
        public float Throttle;
        public float Steer;
        public bool Handbrake;
        public bool BrakeInput;

        public Rigidbody Body { get; private set; }
        public float SpeedKmh => Body != null ? Body.linearVelocity.magnitude * 3.6f : 0f;
        public float SignedForwardSpeed => Body != null ? Vector3.Dot(transform.forward, Body.linearVelocity) : 0f;
        public bool IsGrounded { get; private set; }
        public int GroundedWheelCount { get; private set; }
        public float LateralSlipSpeed { get; private set; }
        public bool IsDrifting => IsGrounded && SpeedKmh > 22f && (Handbrake || Mathf.Abs(LateralSlipSpeed) > 4.8f);
        public bool IsWrecked => Health <= 0.01f;

        public event Action<Collision> OnCarCollision;
        public event Action<float> OnDamaged;
        public event Action<CarController> OnWrecked;

        [SerializeField] private Transform _visual;
        private Vector3 _visualLocalEuler;
        private float _prevForwardSpeed;
        private float _upsideDownTimer;
        private float _damageCooldown;
        private readonly float[] _compression = new float[4];
        private readonly bool[] _wheelGrounded = new bool[4];
        private readonly RaycastHit[] _groundHits = new RaycastHit[10];

        private static readonly Vector3[] WheelMountsLocal =
        {
            new Vector3(-0.86f, 0.58f,  1.40f),
            new Vector3( 0.86f, 0.58f,  1.40f),
            new Vector3(-0.86f, 0.58f, -1.32f),
            new Vector3( 0.86f, 0.58f, -1.32f),
        };

        public void SetVisual(Transform visual) { _visual = visual; }

        public void SetInput(float throttle, float steer, bool brake, bool handbrake = false)
        {
            if (IsWrecked)
            {
                Throttle = 0f;
                Steer = 0f;
                BrakeInput = true;
                Handbrake = true;
                return;
            }
            Throttle = Mathf.Clamp(throttle, -1f, 1f);
            Steer = Mathf.Clamp(steer, -1f, 1f);
            BrakeInput = brake;
            Handbrake = handbrake;
        }

        public void ApplyDamage(float amount)
        {
            if (amount <= 0f || IsWrecked) return;
            Health = Mathf.Max(0f, Health - amount);
            OnDamaged?.Invoke(amount);
            if (IsWrecked)
            {
                Throttle = 0f;
                BrakeInput = true;
                Handbrake = true;
                OnWrecked?.Invoke(this);
            }
        }

        public void RepairFull()
        {
            Health = Mathf.Max(10f, MaxHealth);
        }

        private void Awake()
        {
            if (!All.Contains(this)) All.Add(this);
            Body = GetComponent<Rigidbody>();
            Body.mass = 1250f;
            Body.centerOfMass = new Vector3(0f, 0.28f, 0f);
            Body.linearDamping = 0f;
            Body.angularDamping = 4.5f;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            Body.constraints = RigidbodyConstraints.None;

            var box = GetComponent<BoxCollider>();
            if (box != null && box.center.y < 0.75f)
            {
                box.size = new Vector3(1.88f, 1.02f, 4.24f);
                box.center = new Vector3(0f, 0.80f, 0f);
            }

            if (Health <= 0f || MaxHealth <= 0f)
            {
                MaxHealth = 130f;
                Health = MaxHealth;
            }

            if (_visual == null) _visual = transform.Find("Visual");
            for (int i = 0; i < 4; i++) _compression[i] = 0.118f;
        }

        private void OnDestroy()
        {
            All.Remove(this);
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (_damageCooldown > 0f) _damageCooldown -= dt;

            Vector3 vel = Body.linearVelocity;
            float forwardSpeed = Vector3.Dot(vel, transform.forward);
            float absSpeed = vel.magnitude;

            Vector3 downDir = -transform.up;
            float maxRay = RestLength + WheelRadius;
            Vector3 avgNormal = Vector3.zero;
            int groundedCount = 0;

            for (int i = 0; i < 4; i++)
            {
                Vector3 mountWorld = transform.TransformPoint(WheelMountsLocal[i]);
                int hitCount = Physics.RaycastNonAlloc(mountWorld, downDir, _groundHits, maxRay);
                float bestDist = float.MaxValue;
                Vector3 bestNormal = Vector3.up;
                bool found = false;

                for (int h = 0; h < hitCount; h++)
                {
                    var col = _groundHits[h].collider;
                    if (col == null || col.transform.IsChildOf(transform)) continue;
                    if (_groundHits[h].normal.y < 0.50f) continue;
                    if (_groundHits[h].distance < bestDist)
                    {
                        bestDist = _groundHits[h].distance;
                        bestNormal = _groundHits[h].normal;
                        found = true;
                    }
                }

                _wheelGrounded[i] = found;
                if (found)
                {
                    groundedCount++;
                    avgNormal += bestNormal;

                    float springLen = Mathf.Clamp(bestDist - WheelRadius, 0.04f, RestLength);
                    float newComp = RestLength - springLen;
                    float compVel = (newComp - _compression[i]) / Mathf.Max(dt, 1e-4f);
                    _compression[i] = newComp;

                    float forceMag = Mathf.Max(0f, SpringStiffness * newComp + SpringDamper * compVel);
                    Body.AddForceAtPosition(bestNormal * forceMag, mountWorld, ForceMode.Force);

                    if (WheelSpinners != null && i < WheelSpinners.Length && WheelSpinners[i] != null)
                        WheelSpinners[i].SetVerticalOffset(WheelMountsLocal[i].y - springLen);
                }
                else
                {
                    _compression[i] = 0f;
                    if (WheelSpinners != null && i < WheelSpinners.Length && WheelSpinners[i] != null)
                        WheelSpinners[i].SetVerticalOffset(WheelMountsLocal[i].y - RestLength);
                }
            }

            ApplyAntiRollPair(0, 1);
            ApplyAntiRollPair(2, 3);

            GroundedWheelCount = groundedCount;
            IsGrounded = groundedCount > 0;

            if (IsGrounded)
            {
                avgNormal = avgNormal.sqrMagnitude > 1e-4f ? avgNormal.normalized : Vector3.up;

                float effThrottle = IsWrecked ? 0f : Throttle;
                bool effBrake = IsWrecked || BrakeInput;

                float speedFactor = Mathf.Clamp01(absSpeed / 3.5f);
                float driftTurnBoost = Handbrake ? 1.25f : 1.0f;
                float limit = Mathf.Lerp(0.80f, 0.32f, Mathf.Clamp01(absSpeed / MaxSpeed)) * driftTurnBoost;
                float reverseSign = forwardSpeed < -0.6f ? -1f : 1f;
                float yawRate = (IsWrecked ? 0f : Steer) * SteeringRate * limit * speedFactor * reverseSign;

                Vector3 localAng = transform.InverseTransformDirection(Body.angularVelocity);
                localAng.y = yawRate;
                localAng.x *= 0.92f;
                localAng.z *= 0.90f;
                Body.angularVelocity = transform.TransformDirection(localAng);

                float mass = Mathf.Max(1f, Body.mass);
                Vector3 slopeFwd = Vector3.ProjectOnPlane(transform.forward, avgNormal);
                slopeFwd = slopeFwd.sqrMagnitude > 1e-4f ? slopeFwd.normalized : transform.forward;
                Vector3 slopeRight = Vector3.ProjectOnPlane(transform.right, avgNormal);
                slopeRight = slopeRight.sqrMagnitude > 1e-4f ? slopeRight.normalized : transform.right;

                if (Mathf.Abs(effThrottle) > 0.01f)
                {
                    float top = effThrottle > 0f ? MaxSpeed : ReverseSpeed;
                    float headroom = Mathf.Clamp01(1f - Mathf.Abs(forwardSpeed) / top);
                    float slip = Mathf.Lerp(0.86f, 1f, Mathf.Clamp01(absSpeed / 15f));
                    float climbBoost = (effThrottle > 0f && slopeFwd.y > 0.02f) ? 1.16f : 1.0f;
                    float accel = (EnginePower / mass) * effThrottle * Mathf.Max(0.14f, headroom) * slip * climbBoost;
                    Body.AddForce(slopeFwd * (accel * mass), ForceMode.Force);
                }

                if (effBrake && absSpeed > 0.35f)
                {
                    Body.AddForce(-vel.normalized * BrakePower, ForceMode.Force);
                }

                float latSpeed = Vector3.Dot(vel, slopeRight);
                LateralSlipSpeed = latSpeed;
                if (Mathf.Abs(latSpeed) > 0.002f)
                {
                    float gripK = Handbrake ? HandbrakeGrip : Grip;
                    Body.AddForce(-slopeRight * (latSpeed * mass * gripK), ForceMode.Force);
                }

                if (absSpeed > 0.5f)
                {
                    float dragA = Drag * absSpeed * absSpeed;
                    Body.AddForce(-vel.normalized * (dragA * mass), ForceMode.Force);
                }
            }
            else
            {
                LateralSlipSpeed = 0f;
            }

            if (!IsGrounded || transform.up.y < 0.68f)
            {
                Vector3 uprightTorque = Vector3.Cross(transform.up, Vector3.up);
                Body.AddTorque(uprightTorque * (Body.mass * 13f), ForceMode.Force);
            }

            if (transform.up.y < 0.25f && absSpeed < 3.0f)
            {
                _upsideDownTimer += dt;
                if (_upsideDownTimer > 1.4f)
                {
                    _upsideDownTimer = 0f;
                    Teleport(transform.position + Vector3.up * 0.8f, transform.eulerAngles.y);
                }
            }
            else
            {
                _upsideDownTimer = 0f;
            }

            if (WheelSpinners != null)
            {
                float spinDeltaDeg = SignedForwardSpeed * dt / Mathf.Max(0.2f, WheelRadius) * Mathf.Rad2Deg;
                float steerDeg = Steer * 26f;
                for (int i = 0; i < WheelSpinners.Length; i++)
                {
                    if (WheelSpinners[i] == null) continue;
                    WheelSpinners[i].SetPose(spinDeltaDeg, WheelSpinners[i].FrontWheel ? steerDeg : 0f);
                }
            }

            float forwardAccel = (forwardSpeed - _prevForwardSpeed) / Mathf.Max(dt, 1e-4f);
            _prevForwardSpeed = forwardSpeed;
            if (_visual != null)
            {
                Vector3 localVel = transform.InverseTransformDirection(Body.linearVelocity);
                float targetRoll = Mathf.Clamp(-localVel.x * 0.45f, -10f, 10f) * BodyRoll * 0.1f;
                float targetPitch = Mathf.Clamp(-forwardAccel * 0.20f, -6f, 6f) * (BodyPitch / 3f);
                _visualLocalEuler = Vector3.Lerp(_visualLocalEuler,
                    new Vector3(targetPitch, 0f, targetRoll), dt * 8f);
                _visual.localRotation = Quaternion.Euler(_visualLocalEuler);
            }
        }

        private void ApplyAntiRollPair(int leftIdx, int rightIdx)
        {
            if (!_wheelGrounded[leftIdx] && !_wheelGrounded[rightIdx]) return;
            float diff = _compression[leftIdx] - _compression[rightIdx];
            float antiForce = diff * AntiRollStiffness;
            if (_wheelGrounded[leftIdx])
                Body.AddForceAtPosition(-transform.up * antiForce, transform.TransformPoint(WheelMountsLocal[leftIdx]), ForceMode.Force);
            if (_wheelGrounded[rightIdx])
                Body.AddForceAtPosition(transform.up * antiForce, transform.TransformPoint(WheelMountsLocal[rightIdx]), ForceMode.Force);
        }

        private void OnCollisionEnter(Collision collision)
        {
            // 仅对墙体/车辆的横向或正面撞击计算车损（排除坡道落地的纯垂直接触法线）
            if (_damageCooldown <= 0f && collision.contactCount > 0)
            {
                Vector3 n = collision.GetContact(0).normal;
                if (Mathf.Abs(n.y) < 0.65f)
                {
                    float relSpeed = collision.relativeVelocity.magnitude;
                    if (relSpeed > 9.5f)
                    {
                        _damageCooldown = 0.25f;
                        ApplyDamage((relSpeed - 8.5f) * 1.15f);
                    }
                }
            }
            OnCarCollision?.Invoke(collision);
        }

        public bool IsFast => SpeedKmh > 90f;

        public void Teleport(Vector3 pos, float headingYaw)
        {
            Quaternion rot = Quaternion.Euler(0f, headingYaw, 0f);
            if (Body == null) Body = GetComponent<Rigidbody>();
            Body.position = pos;
            Body.rotation = rot;
            transform.SetPositionAndRotation(pos, rot);
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Physics.SyncTransforms();
            _prevForwardSpeed = 0f;
            for (int i = 0; i < 4; i++) _compression[i] = 0.118f;
        }
    }
}
