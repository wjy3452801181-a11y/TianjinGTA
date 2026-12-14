using UnityEngine;

namespace TianjinGTA
{
    public enum VehicleKind
    {
        PlayerSport = 0,
        TianjinTaxi = 1,
        RideShareEV = 2,
        CityVan = 3,
        UrbanSUV = 4,
        PoliceCruiser = 5
    }

    /// <summary>
    /// 天津特色车型参数表：定义不同车型的名称、尺寸比例、性能手感与耐久上限。
    /// </summary>
    public struct VehicleSpec
    {
        public VehicleKind Kind;
        public string DisplayName;
        public Color PrimaryColor;
        public Color SecondaryColor;
        public Vector3 ChassisScale;
        public Vector3 CabinScale;
        public float CabinOffsetY;
        public float CabinOffsetZ;
        public float MaxSpeed;
        public float EnginePower;
        public float Grip;
        public float HandbrakeGrip;
        public float MaxHealth;
        public bool HasTaxiSign;
        public bool IsPolice;

        public static VehicleSpec Get(VehicleKind kind, int colorVariant = 0)
        {
            switch (kind)
            {
                case VehicleKind.TianjinTaxi:
                    // 天津经典黄绿/薄荷青蓝双拼出租车 + 发光 TAXI 顶灯
                    Color taxiTop = (colorVariant % 2 == 0)
                        ? new Color(0.95f, 0.78f, 0.12f)
                        : new Color(0.12f, 0.68f, 0.72f);
                    return new VehicleSpec
                    {
                        Kind = kind,
                        DisplayName = "津门出租车",
                        PrimaryColor = taxiTop,
                        SecondaryColor = new Color(0.14f, 0.52f, 0.36f),
                        ChassisScale = new Vector3(1.82f, 0.84f, 4.22f),
                        CabinScale = new Vector3(1.64f, 0.72f, 2.15f),
                        CabinOffsetY = 1.40f,
                        CabinOffsetZ = -0.18f,
                        MaxSpeed = 40f,
                        EnginePower = 15200f,
                        Grip = 9.4f,
                        HandbrakeGrip = 1.65f,
                        MaxHealth = 115f,
                        HasTaxiSign = true
                    };

                case VehicleKind.RideShareEV:
                    Color[] evColors =
                    {
                        new Color(0.92f, 0.94f, 0.96f),
                        new Color(0.68f, 0.80f, 0.90f),
                        new Color(0.24f, 0.27f, 0.32f)
                    };
                    Color cEv = evColors[Mathf.Abs(colorVariant) % evColors.Length];
                    return new VehicleSpec
                    {
                        Kind = kind,
                        DisplayName = "新能源网约车",
                        PrimaryColor = cEv,
                        SecondaryColor = cEv,
                        ChassisScale = new Vector3(1.86f, 0.84f, 4.36f),
                        CabinScale = new Vector3(1.66f, 0.70f, 2.25f),
                        CabinOffsetY = 1.38f,
                        CabinOffsetZ = -0.15f,
                        MaxSpeed = 42f,
                        EnginePower = 16800f,
                        Grip = 9.8f,
                        HandbrakeGrip = 1.75f,
                        MaxHealth = 110f
                    };

                case VehicleKind.CityVan:
                    Color[] vanColors =
                    {
                        new Color(0.76f, 0.78f, 0.80f),
                        new Color(0.86f, 0.85f, 0.82f),
                        new Color(0.32f, 0.44f, 0.62f)
                    };
                    Color cVan = vanColors[Mathf.Abs(colorVariant) % vanColors.Length];
                    return new VehicleSpec
                    {
                        Kind = kind,
                        DisplayName = "货运面包车",
                        PrimaryColor = cVan,
                        SecondaryColor = cVan,
                        ChassisScale = new Vector3(1.88f, 1.08f, 4.35f),
                        CabinScale = new Vector3(1.78f, 0.86f, 3.45f),
                        CabinOffsetY = 1.56f,
                        CabinOffsetZ = -0.12f,
                        MaxSpeed = 35f,
                        EnginePower = 14500f,
                        Grip = 8.6f,
                        HandbrakeGrip = 1.9f,
                        MaxHealth = 160f
                    };

                case VehicleKind.UrbanSUV:
                    Color[] suvColors =
                    {
                        new Color(0.16f, 0.20f, 0.28f),
                        new Color(0.38f, 0.32f, 0.26f),
                        new Color(0.55f, 0.16f, 0.18f)
                    };
                    Color cSuv = suvColors[Mathf.Abs(colorVariant) % suvColors.Length];
                    return new VehicleSpec
                    {
                        Kind = kind,
                        DisplayName = "城市越野 SUV",
                        PrimaryColor = cSuv,
                        SecondaryColor = cSuv,
                        ChassisScale = new Vector3(1.96f, 0.98f, 4.48f),
                        CabinScale = new Vector3(1.78f, 0.78f, 2.75f),
                        CabinOffsetY = 1.52f,
                        CabinOffsetZ = -0.25f,
                        MaxSpeed = 41f,
                        EnginePower = 17200f,
                        Grip = 9.2f,
                        HandbrakeGrip = 1.7f,
                        MaxHealth = 175f
                    };

                case VehicleKind.PoliceCruiser:
                    return new VehicleSpec
                    {
                        Kind = kind,
                        DisplayName = "警用巡逻车",
                        PrimaryColor = Color.white,
                        SecondaryColor = new Color(0.10f, 0.22f, 0.62f),
                        ChassisScale = new Vector3(1.88f, 0.86f, 4.32f),
                        CabinScale = new Vector3(1.68f, 0.72f, 2.12f),
                        CabinOffsetY = 1.42f,
                        CabinOffsetZ = -0.22f,
                        MaxSpeed = 46f,
                        EnginePower = 17800f,
                        Grip = 10.0f,
                        HandbrakeGrip = 1.7f,
                        MaxHealth = 150f,
                        IsPolice = true
                    };

                default:
                    return new VehicleSpec
                    {
                        Kind = VehicleKind.PlayerSport,
                        DisplayName = "改装街跑",
                        PrimaryColor = new Color(0.80f, 0.16f, 0.16f),
                        SecondaryColor = new Color(0.15f, 0.15f, 0.17f),
                        ChassisScale = new Vector3(1.90f, 0.80f, 4.32f),
                        CabinScale = new Vector3(1.64f, 0.66f, 1.96f),
                        CabinOffsetY = 1.34f,
                        CabinOffsetZ = -0.28f,
                        MaxSpeed = 46f,
                        EnginePower = 17600f,
                        Grip = 9.7f,
                        HandbrakeGrip = 1.55f,
                        MaxHealth = 130f
                    };
            }
        }
    }
}
