using UnityEngine;

namespace TianjinGTA
{
    public enum AudioChimeKind
    {
        MissionStart,
        MissionComplete,
        WantedUp,
        Busted,
        SafehouseHeal,
        CarJack
    }

    /// <summary>
    /// 零外部音频资产的纯代码实时合成音效系统（PCM 波形合成）：
    /// - 多谐波引擎轰鸣循环（随车速与油门实时变调）
    /// - 手刹漂移轮胎尖啸循环
    /// - 远近衰减红蓝警笛长鸣循环
    /// - 撞击重低音与金属碰撞瞬态、任务与通缉提示音
    /// </summary>
    public class ProceduralAudioSystem : MonoBehaviour
    {
        public static ProceduralAudioSystem Instance { get; private set; }

        public PlayerController Player;
        public WantedSystem Wanted;

        public AudioClip EngineClip { get; private set; }
        public AudioClip DriftClip { get; private set; }
        public AudioClip SirenClip { get; private set; }
        public bool IsInitialized { get; private set; }
        public float CurrentEnginePitch => _engineSource != null ? _engineSource.pitch : 1f;

        private AudioSource _engineSource;
        private AudioSource _driftSource;
        private AudioSource _sirenSource;
        private AudioSource _sfxSource;

        private AudioClip _crashClip;
        private AudioClip _missionStartClip;
        private AudioClip _missionCompleteClip;
        private AudioClip _wantedUpClip;
        private AudioClip _bustedClip;
        private AudioClip _healClip;
        private AudioClip _jackClip;

        private int _lastWantedLevel = -1;
        private float _policeScanTimer;
        private float _nearestPoliceDist = 999f;

        private const int SampleRate = 22050;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            BuildAllClips();
            SetupSources();
            IsInitialized = true;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void BuildAllClips()
        {
            EngineClip = BuildEngineLoopClip();
            DriftClip = BuildDriftScreechLoopClip();
            SirenClip = BuildPoliceSirenLoopClip();
            _crashClip = BuildCrashImpactClip();

            _missionStartClip = BuildMelodyClip("Chime_MissionStart", new[] { 523.25f, 659.25f, 783.99f }, 0.09f);
            _missionCompleteClip = BuildMelodyClip("Chime_MissionDone", new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.12f);
            _wantedUpClip = BuildMelodyClip("Chime_WantedUp", new[] { 440f, 622.25f }, 0.08f);
            _bustedClip = BuildMelodyClip("Chime_Busted", new[] { 329.63f, 246.94f, 164.81f }, 0.18f);
            _healClip = BuildMelodyClip("Chime_Heal", new[] { 349.23f, 440f, 523.25f }, 0.10f);
            _jackClip = BuildMelodyClip("Chime_Jack", new[] { 293.66f, 440f }, 0.06f);
        }

        private void SetupSources()
        {
            _engineSource = CreateLoopSource("Audio_Engine", EngineClip, 0f);
            _driftSource = CreateLoopSource("Audio_Drift", DriftClip, 0f);
            _sirenSource = CreateLoopSource("Audio_Siren", SirenClip, 0f);

            var sfxGo = new GameObject("Audio_SFX");
            sfxGo.transform.SetParent(transform, false);
            _sfxSource = sfxGo.AddComponent<AudioSource>();
            _sfxSource.spatialBlend = 0f;
            _sfxSource.playOnAwake = false;
        }

        private AudioSource CreateLoopSource(string childName, AudioClip clip, float initialVol)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.loop = true;
            src.spatialBlend = 0f;
            src.volume = initialVol;
            src.playOnAwake = false;
            src.Play();
            return src;
        }

        private static AudioClip BuildEngineLoopClip()
        {
            // 55 Hz 基频，1.0 秒恰好整 55 个周期，首尾零相位无缝循环
            int samples = SampleRate;
            var data = new float[samples];
            const float baseFreq = 55f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float p = 2f * Mathf.PI * baseFreq * t;
                float rumble = 0.45f * Mathf.Sin(p)
                             + 0.30f * Mathf.Sin(2f * p + 0.4f)
                             + 0.18f * Mathf.Sin(3f * p)
                             + 0.10f * Mathf.Sin(4f * p + 1.1f);
                // 轻微点火脉冲纹理（11 Hz 偶次调制，整周期）
                float pulse = 0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * 11f * t);
                data[i] = Mathf.Clamp(rumble * pulse * 0.72f, -0.95f, 0.95f);
            }
            var clip = AudioClip.Create("Proc_EngineLoop", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildDriftScreechLoopClip()
        {
            int samples = SampleRate;
            var data = new float[samples];
            uint seed = 0x9E3779B9u;
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                seed = seed * 1664525u + 1013904223u;
                float white = ((seed >> 9) / 8388607.5f) - 1f;
                lp = lp * 0.72f + white * 0.28f;
                float hpNoise = white - lp;

                float squeal = 0.45f * Mathf.Sin(2f * Mathf.PI * 1320f * t + 1.4f * Mathf.Sin(2f * Mathf.PI * 24f * t))
                             + 0.28f * Mathf.Sin(2f * Mathf.PI * 1760f * t);
                // 首尾 32 采样微渐变防爆音
                float edge = 1f;
                if (i < 64) edge = i / 64f;
                else if (i > samples - 64) edge = (samples - i) / 64f;
                data[i] = Mathf.Clamp((hpNoise * 0.38f + squeal * 0.45f) * edge, -0.9f, 0.9f);
            }
            var clip = AudioClip.Create("Proc_DriftLoop", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildPoliceSirenLoopClip()
        {
            // 1.6 秒完整警笛 Wail 周期
            int samples = Mathf.RoundToInt(SampleRate * 1.6f);
            var data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float u = i / (float)samples;
                float lfo = 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * u);
                float freq = Mathf.Lerp(620f, 1180f, lfo);
                phase += 2f * Mathf.PI * freq / SampleRate;
                float wave = 0.65f * Mathf.Sin(phase) + 0.22f * Mathf.Sin(phase * 2f) + 0.08f * Mathf.Sin(phase * 3f);
                data[i] = Mathf.Clamp(wave * 0.6f, -0.9f, 0.9f);
            }
            var clip = AudioClip.Create("Proc_SirenLoop", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildCrashImpactClip()
        {
            int samples = Mathf.RoundToInt(SampleRate * 0.42f);
            var data = new float[samples];
            uint seed = 0x12345678u;
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Exp(-t * 9.5f);
                float bodyFreq = Mathf.Lerp(135f, 38f, Mathf.Clamp01(t * 4.5f));
                phase += 2f * Mathf.PI * bodyFreq / SampleRate;

                seed = seed * 1664525u + 1013904223u;
                float crunch = (((seed >> 9) / 8388607.5f) - 1f) * Mathf.Exp(-t * 16f);
                float thud = Mathf.Sin(phase) * env;
                data[i] = Mathf.Clamp((thud * 0.72f + crunch * 0.55f), -0.98f, 0.98f);
            }
            var clip = AudioClip.Create("Proc_Crash", samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildMelodyClip(string name, float[] notesHz, float noteDuration)
        {
            int perNote = Mathf.Max(256, Mathf.RoundToInt(SampleRate * noteDuration));
            int tail = Mathf.RoundToInt(SampleRate * 0.08f);
            int total = perNote * notesHz.Length + tail;
            var data = new float[total];

            for (int n = 0; n < notesHz.Length; n++)
            {
                float freq = notesHz[n];
                int start = n * perNote;
                int len = perNote + tail;
                for (int i = 0; i < len && start + i < total; i++)
                {
                    float t = i / (float)SampleRate;
                    float attack = Mathf.Clamp01(i / (SampleRate * 0.008f));
                    float decay = Mathf.Exp(-t * 10f);
                    float tone = 0.65f * Mathf.Sin(2f * Mathf.PI * freq * t)
                               + 0.25f * Mathf.Sin(2f * Mathf.PI * freq * 2f * t);
                    data[start + i] = Mathf.Clamp(data[start + i] + tone * attack * decay * 0.45f, -0.95f, 0.95f);
                }
            }
            var clip = AudioClip.Create(name, total, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public void PlayCrash(float intensity = 0.8f)
        {
            if (_sfxSource == null || _crashClip == null) return;
            _sfxSource.PlayOneShot(_crashClip, Mathf.Clamp(intensity, 0.15f, 1.0f));
        }

        public void PlayChime(AudioChimeKind kind)
        {
            if (_sfxSource == null) return;
            AudioClip clip = kind switch
            {
                AudioChimeKind.MissionStart => _missionStartClip,
                AudioChimeKind.MissionComplete => _missionCompleteClip,
                AudioChimeKind.WantedUp => _wantedUpClip,
                AudioChimeKind.Busted => _bustedClip,
                AudioChimeKind.SafehouseHeal => _healClip,
                AudioChimeKind.CarJack => _jackClip,
                _ => null
            };
            if (clip != null) _sfxSource.PlayOneShot(clip, 0.65f);
        }

        private void Update()
        {
            if (Player == null) Player = PlayerController.Instance;
            if (Wanted == null) Wanted = WantedSystem.Instance;

            // 1) 引擎与漂移胎噪
            CarController car = Player != null ? Player.Vehicle : null;
            if (car != null && !car.IsWrecked)
            {
                float speedNorm = Mathf.Clamp01(car.SpeedKmh / 130f);
                // 模拟 4 档自动变速箱转速爬升与换挡回落感
                float gearSaw = (car.SpeedKmh % 34f) / 34f;
                float throttleBoost = Mathf.Abs(car.Throttle) * 0.24f;
                float targetPitch = 0.72f + speedNorm * 1.15f + gearSaw * 0.28f + throttleBoost;
                float targetVol = 0.11f + speedNorm * 0.16f + Mathf.Abs(car.Throttle) * 0.10f;

                _engineSource.pitch = Mathf.Lerp(_engineSource.pitch, targetPitch, Time.deltaTime * 8f);
                _engineSource.volume = Mathf.Lerp(_engineSource.volume, targetVol, Time.deltaTime * 8f);

                float driftVol = car.IsDrifting
                    ? Mathf.Clamp01((Mathf.Abs(car.LateralSlipSpeed) - 2.5f) / 8f + (car.Handbrake ? 0.45f : 0f)) * 0.26f
                    : 0f;
                _driftSource.volume = Mathf.Lerp(_driftSource.volume, driftVol, Time.deltaTime * 10f);
                _driftSource.pitch = Mathf.Lerp(0.92f, 1.15f, speedNorm);
            }
            else
            {
                _engineSource.volume = Mathf.Lerp(_engineSource.volume, 0f, Time.deltaTime * 8f);
                _driftSource.volume = Mathf.Lerp(_driftSource.volume, 0f, Time.deltaTime * 10f);
            }

            // 2) 通缉升星音效与警笛距离混音
            if (Wanted != null)
            {
                if (_lastWantedLevel >= 0 && Wanted.Level > _lastWantedLevel)
                    PlayChime(AudioChimeKind.WantedUp);
                _lastWantedLevel = Wanted.Level;

                _policeScanTimer -= Time.deltaTime;
                if (_policeScanTimer <= 0f)
                {
                    _policeScanTimer = 0.25f;
                    _nearestPoliceDist = 999f;
                    if (Wanted.Level > 0 && Wanted.PlayerTarget != null)
                    {
                        Vector3 pPos = Wanted.PlayerTarget.position;
                        var units = PoliceCarAI.Active;
                        for (int i = 0; i < units.Count; i++)
                        {
                            if (units[i] == null) continue;
                            float d = Vector3.Distance(units[i].transform.position, pPos);
                            if (d < _nearestPoliceDist) _nearestPoliceDist = d;
                        }
                    }
                }

                float targetSiren = (Wanted.Level > 0 && _nearestPoliceDist < 165f)
                    ? Mathf.Clamp01(1f - _nearestPoliceDist / 165f) * 0.24f
                    : 0f;
                _sirenSource.volume = Mathf.Lerp(_sirenSource.volume, targetSiren, Time.deltaTime * 5f);
            }
        }
    }
}
