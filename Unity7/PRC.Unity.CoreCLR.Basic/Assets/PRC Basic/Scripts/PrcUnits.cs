using System.Collections.Generic;
using UnityEngine;
using N = System.Numerics;
using P = PRC.GRPC;

namespace PrcBasic
{
    /// <summary>
    /// Between PRC's units and Unity's.
    ///
    /// PRC: millimetres, Z up, right-handed. A frame is a 4x4 matrix with its X, Y and Z axes
    /// in rows 1 to 3 and its origin in row 4 (as System.Numerics.Matrix4x4).
    /// Unity: metres, Y up, left-handed.
    ///
    /// PRC (x, y, z) in millimetres is Unity (x, z, y) in metres. Swapping Y and Z mirrors the
    /// space, so a PRC frame's X, Y and Z axes are a Unity rotation's right, forward and up,
    /// and triangles change their winding.
    ///
    /// The robot stands at Unity's origin, so PRC's world and Unity's world are the same place.
    /// </summary>
    public static class PrcUnits
    {
        public static P.Vector3 XAxis => new P.Vector3 { X = 1 };
        public static P.Vector3 YAxis => new P.Vector3 { Y = 1 };

        public static P.Vector3 ToPrc(Vector3 metres)
        {
            return new P.Vector3 { X = metres.x * 1000f, Y = metres.z * 1000f, Z = metres.y * 1000f };
        }

        public static Vector3 ToUnity(P.Vector3 millimetres)
        {
            return new Vector3(millimetres.X, millimetres.Z, millimetres.Y) / 1000f;
        }

        /// <summary>The origin of a PRC frame, in Unity.</summary>
        public static Vector3 Position(P.Matrix4x4 frame)
        {
            return new Vector3(frame.M41, frame.M43, frame.M42) / 1000f;
        }

        /// <summary>The orientation of a PRC frame, in Unity: its Y axis is forward, its Z axis up.</summary>
        public static Quaternion Rotation(P.Matrix4x4 frame)
        {
            return Quaternion.LookRotation(new Vector3(frame.M21, frame.M23, frame.M22), new Vector3(frame.M31, frame.M33, frame.M32));
        }

        /// <summary>A PRC frame from an origin (mm) and its X and Y axes; Z is X × Y.</summary>
        public static P.CartesianPosition Frame(P.Vector3 origin, P.Vector3 xAxis, P.Vector3 yAxis)
        {
            return new P.CartesianPosition { Cs = new P.CoordinateSystem { Origin = origin, XAxis = xAxis, YAxis = yAxis } };
        }

        /// <summary>The robot's base: PRC's world frame, where the robot stands.</summary>
        public static P.Base WorldBase()
        {
            return new P.Base { BaseId = "World", BaseType = P.FrameType.Fixed, BaseFrame = Frame(new P.Vector3(), XAxis, YAxis) };
        }

        /// <summary>
        /// A PRC mesh as a Unity mesh, placed by its PolyMesh's transform. PRC faces have four
        /// corners; a triangle repeats its third one.
        /// </summary>
        public static Mesh ToUnityMesh(P.Mesh source, P.Matrix4x4 placement)
        {
            N.Matrix4x4 place = placement != null && placement.M44 != 0f ? ToNumerics(placement) : N.Matrix4x4.Identity;
            var vertices = new Vector3[source.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                P.Vector3 v = source.Vertices[i];
                N.Vector3 placed = N.Vector3.Transform(new N.Vector3(v.X, v.Y, v.Z), place);
                vertices[i] = new Vector3(placed.X, placed.Z, placed.Y) / 1000f;
            }

            var triangles = new List<int>(source.Faces.Count * 6);
            foreach (P.Int4 face in source.Faces)
            {
                triangles.Add(face.X); triangles.Add(face.Z); triangles.Add(face.Y); // winding reversed
                if (face.W != face.Z)
                {
                    triangles.Add(face.X); triangles.Add(face.W); triangles.Add(face.Z);
                }
            }

            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>PRC sends a mesh colour as A, R, G, B from 0 to 255.</summary>
        public static Color ToUnityColor(P.Int4 argb)
        {
            if (argb == null || argb.X + argb.Y + argb.Z + argb.W == 0) return new Color(0.6f, 0.6f, 0.6f);
            return new Color32((byte)argb.Y, (byte)argb.Z, (byte)argb.W, 255);
        }

        static N.Matrix4x4 ToNumerics(P.Matrix4x4 m)
        {
            return new N.Matrix4x4(m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
                                   m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44);
        }
    }
}
