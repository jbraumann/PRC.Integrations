using System.Collections.Generic;
using UnityEngine;
using N = System.Numerics;
using PrcMesh = PRC.Core.Geometry.Mesh;
using PrcPolyMesh = PRC.Core.Geometry.PolyMesh;

namespace PRC.Unity
{
    /// <summary>
    /// Conversions between PRC and Unity.
    ///
    /// PRC: millimetres, right-handed, Z up, matrices as System.Numerics.Matrix4x4 with the
    /// frame's axes in rows 1-3 and its origin in row 4 (row vectors).
    /// Unity: metres, left-handed, Y up.
    ///
    /// The mapping swaps Y and Z: PRC (x, y, z) is Unity (x, z, y). A swap is a reflection, so
    /// triangle winding is reversed, and a PRC frame (X, Y, Z) becomes a Unity rotation with
    /// right = X, forward = Y, up = Z.
    ///
    /// Everything here is relative to a "cell origin": PRC's world is the local space of
    /// whichever Transform the caller treats as the robot cell (the PrcRobot's transform).
    /// </summary>
    public static class PrcConvert
    {
        public const float MillimetresPerMetre = 1000f;

        // ---------------------------------------------------------------- points and directions

        public static Vector3 ToUnityPoint(N.Vector3 millimetres)
        {
            return new Vector3(millimetres.X, millimetres.Z, millimetres.Y) / MillimetresPerMetre;
        }

        public static Vector3 ToUnityDirection(N.Vector3 direction)
        {
            return new Vector3(direction.X, direction.Z, direction.Y);
        }

        public static N.Vector3 ToPrcPoint(Vector3 metres)
        {
            return new N.Vector3(metres.x, metres.z, metres.y) * MillimetresPerMetre;
        }

        public static N.Vector3 ToPrcDirection(Vector3 direction)
        {
            return new N.Vector3(direction.x, direction.z, direction.y);
        }

        // ---------------------------------------------------------------- frames

        /// <summary>A PRC frame or link matrix as a Unity position and rotation in the cell's local space.</summary>
        public static void ToUnityPose(in N.Matrix4x4 matrix, out Vector3 position, out Quaternion rotation)
        {
            position = new Vector3(matrix.M41, matrix.M43, matrix.M42) / MillimetresPerMetre;
            Vector3 forward = new Vector3(matrix.M21, matrix.M23, matrix.M22); // PRC Y
            Vector3 up = new Vector3(matrix.M31, matrix.M33, matrix.M32);      // PRC Z
            rotation = Quaternion.LookRotation(forward, up);
        }

        public static Pose ToUnityPose(in N.Matrix4x4 matrix)
        {
            ToUnityPose(matrix, out Vector3 position, out Quaternion rotation);
            return new Pose(position, rotation);
        }

        /// <summary>A Unity pose in the cell's local space as a PRC frame (mm).</summary>
        public static N.Matrix4x4 ToPrcMatrix(Vector3 position, Quaternion rotation)
        {
            Vector3 x = rotation * Vector3.right;
            Vector3 y = rotation * Vector3.forward;
            Vector3 z = rotation * Vector3.up;
            return new N.Matrix4x4(
                x.x, x.z, x.y, 0f,
                y.x, y.z, y.y, 0f,
                z.x, z.z, z.y, 0f,
                position.x * MillimetresPerMetre, position.z * MillimetresPerMetre, position.y * MillimetresPerMetre, 1f);
        }

        /// <summary>
        /// The pose of <paramref name="transform"/> as a PRC frame, expressed in
        /// <paramref name="cell"/> (world space when null). Scale is ignored.
        /// </summary>
        public static N.Matrix4x4 ToPrcMatrix(Transform transform, Transform cell)
        {
            if (cell == null) return ToPrcMatrix(transform.position, transform.rotation);
            return ToPrcMatrix(cell.InverseTransformPoint(transform.position), Quaternion.Inverse(cell.rotation) * transform.rotation);
        }

        /// <summary>
        /// A frame from a position and the direction its Z axis (a tool's approach direction)
        /// points, with X as close to <paramref name="xHint"/> as a perpendicular axis can be.
        /// All in Unity coordinates of the cell.
        /// </summary>
        public static N.Matrix4x4 ToPrcMatrix(Vector3 position, Vector3 zAxis, Vector3 xHint)
        {
            Vector3 z = zAxis.normalized;
            Vector3 x = Vector3.ProjectOnPlane(xHint, z);
            if (x.sqrMagnitude < 1e-8f) x = Vector3.ProjectOnPlane(Mathf.Abs(z.x) < 0.9f ? Vector3.right : Vector3.forward, z);
            x.Normalize();
            // PRC is right-handed (Y = Z x X). Unity's cross product is the same formula in a
            // mirrored space, so the operands swap.
            Vector3 y = Vector3.Cross(x, z);
            return new N.Matrix4x4(
                x.x, x.z, x.y, 0f,
                y.x, y.z, y.y, 0f,
                z.x, z.z, z.y, 0f,
                position.x * MillimetresPerMetre, position.z * MillimetresPerMetre, position.y * MillimetresPerMetre, 1f);
        }

        // ---------------------------------------------------------------- colours

        /// <summary>PRC stores a mesh colour as (A, R, G, B) in 0-255.</summary>
        public static Color ToUnityColor(N.Vector4 argb)
        {
            if (argb.X <= 0f && argb.Y <= 0f && argb.Z <= 0f && argb.W <= 0f) return new Color(0.6f, 0.6f, 0.6f, 1f);
            return new Color(argb.Y / 255f, argb.Z / 255f, argb.W / 255f, argb.X / 255f);
        }

        public static N.Vector4 ToPrcColor(Color color)
        {
            return new N.Vector4(color.a * 255f, color.r * 255f, color.g * 255f, color.b * 255f);
        }

        // ---------------------------------------------------------------- meshes, PRC to Unity

        /// <summary>
        /// A PRC mesh as a Unity mesh in metres. Quads are split, winding is reversed for the
        /// change of handedness. The mesh's own placement (Mesh.Position) is applied.
        /// </summary>
        public static Mesh ToUnityMesh(PrcMesh source, string name = "PRC Mesh")
        {
            int vertexCount = source.Vertices.Count;
            bool placed = !source.Position.IsIdentity;
            var vertices = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                N.Vector3 v = placed ? N.Vector3.Transform(source.Vertices[i], source.Position) : source.Vertices[i];
                vertices[i] = ToUnityPoint(v);
            }

            var triangles = new List<int>(source.Faces.Count * 6);
            foreach (N.Vector4 face in source.Faces)
            {
                int a = (int)face.X, b = (int)face.Y, c = (int)face.Z, d = (int)face.W;
                if (a >= vertexCount || b >= vertexCount || c >= vertexCount || d >= vertexCount) continue;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                if (d != c)
                {
                    triangles.Add(a); triangles.Add(d); triangles.Add(c);
                }
            }

            var mesh = new Mesh { name = name };
            if (vertexCount > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.triangles = triangles.ToArray();

            if (source.Normals.Count == vertexCount && vertexCount > 0)
            {
                var normals = new Vector3[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                {
                    N.Vector3 n = placed ? N.Vector3.TransformNormal(source.Normals[i], source.Position) : source.Normals[i];
                    normals[i] = ToUnityDirection(n).normalized;
                }
                mesh.normals = normals;
            }
            else
            {
                mesh.RecalculateNormals();
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// A convex hull as a Unity mesh for a convex MeshCollider: positions and triangles
        /// only.
        /// </summary>
        public static Mesh ToUnityColliderMesh(PrcMesh hull, string name = "PRC Hull")
        {
            Mesh mesh = ToUnityMesh(hull, name);
            mesh.normals = null;
            return mesh;
        }

        // ---------------------------------------------------------------- meshes, Unity to PRC

        /// <summary>
        /// A Unity mesh as a PRC mesh in millimetres, with its vertices transformed by
        /// <paramref name="toFrame"/> (mesh space to the PRC frame the mesh is defined in, in
        /// Unity coordinates: a tool's flange, or the cell).
        /// </summary>
        public static PrcMesh ToPrcMesh(Mesh source, Matrix4x4 toFrame, Color color)
        {
            var result = new PrcMesh { Color = ToPrcColor(color) };
            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            bool hasNormals = normals != null && normals.Length == vertices.Length;
            for (int i = 0; i < vertices.Length; i++)
            {
                result.Vertices.Add(ToPrcPoint(toFrame.MultiplyPoint3x4(vertices[i])));
                Vector3 n = hasNormals ? toFrame.MultiplyVector(normals[i]).normalized : Vector3.up;
                result.Normals.Add(ToPrcDirection(n));
            }
            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                int[] triangles = source.GetTriangles(sub);
                for (int i = 0; i + 2 < triangles.Length; i += 3)
                {
                    // A triangle repeats its last index. Winding reversed, see ToUnityMesh.
                    result.Faces.Add(new N.Vector4(triangles[i], triangles[i + 2], triangles[i + 1], triangles[i + 1]));
                }
            }
            result.UpdateBoundingBox();
            return result;
        }

        /// <summary>
        /// Every MeshFilter below <paramref name="root"/> as one PRC PolyMesh, defined in
        /// <paramref name="frame"/>. With <paramref name="convex"/> each mesh is also sent as
        /// a collision hull: PRC's collision check treats a hull as the convex hull of its
        /// vertices, so only pass shapes for which that is acceptable.
        /// </summary>
        public static PrcPolyMesh ToPrcPolyMesh(GameObject root, Transform frame, bool convex, string name = null)
        {
            var poly = new PrcPolyMesh { Name = name ?? root.name };
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                Matrix4x4 toFrame = frame != null
                    ? frame.worldToLocalMatrix * filter.transform.localToWorldMatrix
                    : filter.transform.localToWorldMatrix;
                Color color = Color.gray;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer != null && renderer.sharedMaterial != null && renderer.sharedMaterial.HasProperty("_BaseColor"))
                    color = renderer.sharedMaterial.GetColor("_BaseColor");
                PrcMesh converted = ToPrcMesh(mesh, toFrame, color);
                poly.Meshes.Add(converted);
                if (convex) poly.CollisionConvexHull.Add(PrcMesh.Duplicate(converted));
            }
            return poly;
        }
    }
}
