// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using UnityEngine;

namespace BRGInstancedRenderer
{
    public static partial class BRGHZBBridge
    {
        public static bool SupportsHZBProjection(in Matrix4x4 viewProjMatrix, Vector4 facingDirWorldSpace,
            Vector4 radialDirWorldSpace)
        {
            Vector3 facingAxis = facingDirWorldSpace;
            Vector3 radialAxis = radialDirWorldSpace;
            if (!(facingAxis.sqrMagnitude > 0f) || !(radialAxis.sqrMagnitude > 0f)) return false;
            facingAxis.Normalize();
            radialAxis.Normalize();
            if (!(Mathf.Abs(Vector3.Dot(facingAxis, radialAxis)) <= 1e-5f)) return false;

            Vector3 depthAxis = new Vector3(viewProjMatrix.m20, viewProjMatrix.m21, viewProjMatrix.m22);
            Vector3 wAxis = new Vector3(viewProjMatrix.m30, viewProjMatrix.m31, viewProjMatrix.m32);
            // closest-depth queries assume depth varies only along the facing axis
            if (!ParallelProjectionAxis(depthAxis, facingAxis)) return false;
            bool perspective = viewProjMatrix.m33 == 0f;
            if (perspective)
            {
                if (!(wAxis.sqrMagnitude > 0f) || !ParallelProjectionAxis(wAxis, facingAxis)
                    || viewProjMatrix.m03 != 0f || viewProjMatrix.m13 != 0f) return false;
            }
            else if (wAxis.sqrMagnitude != 0f) return false;

            Vector3 xAxis = new Vector3(viewProjMatrix.m00, viewProjMatrix.m01, viewProjMatrix.m02);
            Vector3 yAxis = new Vector3(viewProjMatrix.m10, viewProjMatrix.m11, viewProjMatrix.m12);
            float xDepth = Vector3.Dot(xAxis, facingAxis);
            float yDepth = Vector3.Dot(yAxis, facingAxis);
            if (!perspective && (!(xDepth * xDepth <= 1e-10f * xAxis.sqrMagnitude)
                || !(yDepth * yDepth <= 1e-10f * yAxis.sqrMagnitude))) return false;
            xAxis -= xDepth * facingAxis;
            yAxis -= yDepth * facingAxis;
            if (!(xAxis.sqrMagnitude > 0f) || !(yAxis.sqrMagnitude > 0f)) return false;

            // the radial probe assumes an unskewed camera XY basis
            Vector3 perpendicular = Vector3.Cross(facingAxis, radialAxis);
            Vector3 axis0 = radialAxis + perpendicular;
            Vector3 axis1 = radialAxis - perpendicular;
            return (ParallelProjectionAxis(xAxis, axis0) && ParallelProjectionAxis(yAxis, axis1))
                || (ParallelProjectionAxis(xAxis, axis1) && ParallelProjectionAxis(yAxis, axis0));
        }

        private static bool ParallelProjectionAxis(Vector3 a, Vector3 b)
        {
            return Vector3.Cross(a, b).sqrMagnitude <= 1e-10f * a.sqrMagnitude * b.sqrMagnitude;
        }
    }
}

#endif
