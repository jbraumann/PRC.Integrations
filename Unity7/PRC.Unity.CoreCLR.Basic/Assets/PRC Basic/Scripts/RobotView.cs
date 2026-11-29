using System.Collections.Generic;
using UnityEngine;
using P = PRC.GRPC;

namespace PrcBasic
{
    /// <summary>
    /// Shows the robot as the server describes it: the links are the server's meshes, and each
    /// robot state from the server places them. Nothing is computed here.
    /// </summary>
    public class RobotView : MonoBehaviour
    {
        [Tooltip("Material of the links. Each mesh keeps the colour the server gives it.")]
        public Material linkMaterial;

        public Material penMaterial;

        [Tooltip("Colour of a link whose axis the server reports out of reach or colliding.")]
        public Color alarmColor = new Color(1f, 0.2f, 0.15f);

        struct Part
        {
            public Renderer Renderer;
            public Color Color;
        }

        readonly List<Transform> links = new List<Transform>();
        readonly List<List<Part>> parts = new List<List<Part>>();
        readonly List<Mesh> meshes = new List<Mesh>();
        MaterialPropertyBlock block;
        Transform root, pen;

        /// <summary>Makes one object per link, base first, from the server's meshes.</summary>
        public void Build(IList<P.PolyMesh> geometry)
        {
            Clear();
            block = new MaterialPropertyBlock();
            root = new GameObject("Links").transform;
            root.SetParent(transform, false);
            root.gameObject.SetActive(false); // hidden until a robot state places the links

            for (int i = 0; i < geometry.Count; i++)
            {
                var link = new GameObject(i == 0 ? "Base" : "Axis " + i).transform;
                link.SetParent(root, false);
                var linkParts = new List<Part>();
                foreach (P.Mesh source in geometry[i].Meshes)
                {
                    if (source.Vertices.Count == 0) continue;
                    Mesh mesh = PrcUnits.ToUnityMesh(source, geometry[i].Transform);
                    meshes.Add(mesh);
                    var part = new GameObject("Mesh");
                    part.transform.SetParent(link, false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = linkMaterial;
                    linkParts.Add(new Part { Renderer = renderer, Color = PrcUnits.ToUnityColor(source.MeshColor) });
                }
                links.Add(link);
                parts.Add(linkParts);
                Tint(i, false);
            }

            pen = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            pen.name = "Pen";
            Destroy(pen.GetComponent<Collider>());
            pen.GetComponent<Renderer>().sharedMaterial = penMaterial;
            pen.SetParent(root, false);
        }

        /// <summary>Places the links where a robot state from the server says they are.</summary>
        public void Show(P.RobotState state)
        {
            if (root == null || state.RobotTransformations.Count == 0) return;

            // The first array is the robot: one frame per link, base first. Further arrays
            // would be external axes, which this sample does not have.
            IList<P.Matrix4x4> frames = state.RobotTransformations[0].Transformation;
            for (int i = 0; i < links.Count && i < frames.Count; i++)
            {
                links[i].SetLocalPositionAndRotation(PrcUnits.Position(frames[i]), PrcUnits.Rotation(frames[i]));
                // Axis n moves link n; an alarm of axis n tints that link.
                bool alarm = i > 0 && i - 1 < state.AxisAlarm.Count && state.AxisAlarm[i - 1];
                Tint(i, alarm);
            }

            // The pen runs from the flange to the TCP, both frames as the server reports them.
            Vector3 flange = PrcUnits.Position(state.FlangeFrame);
            Vector3 tip = PrcUnits.Position(state.ToolFrame);
            Vector3 along = tip - flange;
            if (along.sqrMagnitude > 1e-8f)
            {
                pen.SetLocalPositionAndRotation((flange + tip) * 0.5f, Quaternion.FromToRotation(Vector3.up, along));
                pen.localScale = new Vector3(0.016f, along.magnitude * 0.5f, 0.016f); // Unity's cylinder is 2 m tall
            }
            root.gameObject.SetActive(true);
        }

        void Tint(int link, bool alarm)
        {
            foreach (Part part in parts[link])
            {
                block.SetColor("_BaseColor", alarm ? alarmColor : part.Color);
                part.Renderer.SetPropertyBlock(block);
            }
        }

        void Clear()
        {
            if (root != null) Destroy(root.gameObject);
            foreach (Mesh mesh in meshes) Destroy(mesh);
            meshes.Clear();
            links.Clear();
            parts.Clear();
            root = pen = null;
        }

        void OnDestroy()
        {
            Clear();
        }
    }
}
