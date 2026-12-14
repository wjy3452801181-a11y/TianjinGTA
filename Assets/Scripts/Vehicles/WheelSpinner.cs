using UnityEngine;

namespace TianjinGTA
{
    /// <summary>把车轮挂到视觉根节点下，累计滚动角、绕垂直轴转向，并随射线悬架行程上下伸缩。</summary>
    public class WheelSpinner : MonoBehaviour
    {
        public float Radius = 0.36f;
        public float SteerDegrees = 0f;
        public bool FrontWheel;
        public bool CustomMeshAxleX = false;

        private Transform _self;
        private float _spinAngle;
        private Vector3 _baseLocalPos;
        private bool _posInitialized;
        private static readonly Quaternion CylinderSideways = Quaternion.Euler(0f, 0f, 90f);

        private void Awake()
        {
            _self = transform;
            _baseLocalPos = _self.localPosition;
            _posInitialized = true;
        }

        public void SetVerticalOffset(float localY)
        {
            if (_self == null) _self = transform;
            if (!_posInitialized)
            {
                _baseLocalPos = _self.localPosition;
                _posInitialized = true;
            }
            var lp = _self.localPosition;
            lp.x = _baseLocalPos.x;
            lp.z = _baseLocalPos.z;
            lp.y = Mathf.Lerp(lp.y, localY, 0.45f);
            _self.localPosition = lp;
        }

        /// <summary>轮子姿态：spinDeltaDeg 为本帧绕轮轴滚动增量，steerDeg 为绕车体上方向转向。</summary>
        public void SetPose(float spinDeltaDeg, float steerDeg)
        {
            if (_self == null) _self = transform;
            _spinAngle = Mathf.Repeat(_spinAngle + spinDeltaDeg, 360f);
            SteerDegrees = steerDeg;
            if (CustomMeshAxleX)
            {
                _self.localRotation = Quaternion.Euler(0f, steerDeg, 0f)
                                    * Quaternion.Euler(_spinAngle, 0f, 0f);
            }
            else
            {
                _self.localRotation = Quaternion.Euler(0f, steerDeg, 0f)
                                    * Quaternion.Euler(_spinAngle, 0f, 0f)
                                    * CylinderSideways;
            }
        }
    }
}
