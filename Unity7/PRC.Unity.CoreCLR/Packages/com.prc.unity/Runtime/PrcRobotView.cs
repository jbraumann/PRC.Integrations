using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using N = System.Numerics;
using PrcMesh = PRC.Core.Geometry.Mesh;
using PrcPolyMesh = PRC.Core.Geometry.PolyMesh;
using PrcRobotState = PRC.Core.Primitives.RobotState;

namespace PRC.Unity
{
    /// <summary>
    /// Shows a PrcRobot: one GameObject per link, built after every setup from the meshes the
    /// server sends (PrcRobot.Model), and posed from the server's robot states (SetState). No
    /// kinematics run in Unity.
    ///
    /// The view only computes where the links belong. It moves them itself unless a
    /// PrcPhysicsBody has taken over, which then moves them as kinematic rigidbodies.
    /// </summary>
    [RequireComponent(typeof(PrcRobot))]
    [AddComponentMenu("PRC/PRC Robot View")]
    public class PrcRobotView : MonoBehaviour
    {
        [Tooltip("Material the link materials are copied from; only the base colour changes. Empty: URP Lit.")]
        public Material linkMaterial;

        [Range(0f, 1f)] public float smoothness = 0.55f;
        [Range(0f, 1f)] public float metallic = 0.1f;

        [Tooltip("Tint of a link whose axis PRC flags (out of reach, collision, singularity).")]
        public Color alarmColor = new Color(1f, 0.15f, 0.1f);

        [Tooltip("Joint values shown before the first task, in degrees. Empty: all zero.")]
        public float[] initialAxisValues = { 0f, -90f, 90f, 0f, 0f, 0f };

        /// <summary>The link objects: base, axis 1 to n. Empty before the robot is set up.</summary>
        public IReadOnlyList<Transform> Links => links;

        /// <summary>The flange frame, a child of the last link. Tools are parented to it.</summary>
        public Transform Flange { get; private set; }

        /// <summary>Set by a component that moves the links itself from TargetPoses.</summary>
        public bool ExternallyDriven { get; set; }

        /// <summary>Where each link belongs, in this object's local space.</summary>
        public IReadOnlyList<Pose> TargetPoses => targetPoses;

        /// <summary>True until the next physics step if the last pose was a jump, not a motion.</summary>
        public bool TeleportPending { get; set; }

        public float[] AxisValues { get; private set; } = Array.Empty<float>();

        /// <summary>Raised after the link objects were (re)built.</summary>
        public event Action<PrcRobotView> Built;

        readonly List<Transform> links = new List<Transform>();
        readonly List<Pose> targetPoses = new List<Pose>();
        readonly List<Renderer[]> linkRenderers = new List<Renderer[]>();
        readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        PrcRobot robot;
        Transform root;
        int buildVersion;
        MaterialPropertyBlock block;
        bool[] shownAlarms = Array.Empty<bool>();

        public PrcRobot Robot => robot != null ? robot : (robot = GetComponent<PrcRobot>());

        void OnEnable()
        {
            Robot.SetupCompleted += OnSetupCompleted;
            if (Robot.IsReady && links.Count == 0) Rebuild();
        }

        void OnDisable()
        {
            if (robot != null) robot.SetupCompleted -= OnSetupCompleted;
        }

        void OnDestroy()
        {
            Clear();
        }

        void OnSetupCompleted(PrcRobot _)
        {
            Rebuild();
        }

        // ------------------------------------------------------------------ building

        /// <summary>
        /// Builds the link objects from the robot's geometry, re-attaches its tools and shows
        /// the start position. That takes a round trip to the server, so <see cref="Built"/>
        /// is raised a moment after this method returns.
        /// </summary>
        public async void Rebuild()
        {
            int build = ++buildVersion;
            // The tools outlive a rebuild: take them off the flange before it goes.
            var tools = new List<PrcTool>(GetComponentsInChildren<PrcTool>(true));
            foreach (PrcTool tool in tools) tool.transform.SetParent(transform, false);
            Clear();
            if (Robot.Model == null) return;

            root = new GameObject("Links").transform;
            root.SetParent(transform, false);
            owned.Add(root.gameObject);

            PrcPolyMesh[] geometry = Robot.Model.Geometry ?? Array.Empty<PrcPolyMesh>();
            for (int i = 0; i < geometry.Length; i++)
            {
                var link = new GameObject(i == 0 ? "Base" : "Axis " + i).transform;
                link.SetParent(root, false);
                var renderers = new List<Renderer>();
                PrcPolyMesh poly = geometry[i];
                for (int m = 0; m < poly.Meshes.Count; m++)
                {
                    PrcMesh source = poly.Meshes[m];
                    if (source.Vertices.Count == 0) continue;
                    Mesh mesh = PrcConvert.ToUnityMesh(source, link.name + " mesh " + m);
                    owned.Add(mesh);
                    var part = new GameObject("Mesh " + m);
                    part.transform.SetParent(link, false);
                    part.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = part.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = MaterialFor(PrcConvert.ToUnityColor(source.Color));
                    renderers.Add(renderer);
                }
                links.Add(link);
                linkRenderers.Add(renderers.ToArray());
                targetPoses.Add(Pose.identity);
            }

            if (links.Count > 0)
            {
                Flange = new GameObject("Flange").transform;
                Flange.SetParent(links[links.Count - 1], false);
                Pose flange = PrcConvert.ToUnityPose(Robot.Model.FlangeCS);
                Flange.localPosition = flange.position;
                Flange.localRotation = flange.rotation;
                foreach (PrcTool tool in tools)
                {
                    tool.transform.SetParent(Flange, false);
                    tool.transform.localPosition = Vector3.zero;
                    tool.transform.localRotation = Quaternion.identity;
                }
            }

            shownAlarms = new bool[links.Count];
            TeleportPending = true;
            int axisCount = Robot.Model.AxisCount;
            var start = new float[axisCount];
            if (initialAxisValues != null) Array.Copy(initialAxisValues, start, Math.Min(axisCount, initialAxisValues.Length));

            // Until the links are posed they are where their meshes are stored.
            root.gameObject.SetActive(false);
            try
            {
                await ShowAxisValuesAsync(start);
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
            }
            if (this == null || build != buildVersion || root == null) return;
            root.gameObject.SetActive(true);
            Built?.Invoke(this);
        }

        void Clear()
        {
            foreach (UnityEngine.Object item in owned)
                if (item != null) Destroy(item);
            foreach (Material material in materials.Values)
                if (material != null) Destroy(material);
            owned.Clear();
            materials.Clear();
            links.Clear();
            linkRenderers.Clear();
            targetPoses.Clear();
            Flange = null;
            root = null;
        }

        Material MaterialFor(Color color)
        {
            if (materials.TryGetValue(color, out Material material)) return material;
            if (linkMaterial != null)
            {
                material = new Material(linkMaterial);
            }
            else
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                material = new Material(shader != null ? shader : Shader.Find("Standard"));
                if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
                if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            }
            material.name = "PRC link " + ColorUtility.ToHtmlStringRGB(color);
            if (material.HasProperty(BaseColorId)) material.SetColor(BaseColorId, color);
            else material.color = color;
            materials[color] = material;
            return material;
        }

        // ------------------------------------------------------------------ posing

        /// <summary>
        /// Jumps to joint values in degrees: PrcRobot.GetStateAtAsync, the server's forward
        /// kinematics, which replaces the plan the server holds. False, with a warning, if the
        /// server has no answer.
        /// </summary>
        public async Task<bool> ShowAxisValuesAsync(float[] axisValues)
        {
            int build = buildVersion;
            PrcRobotState state = await Robot.GetStateAtAsync(axisValues);
            if (this == null || build != buildVersion) return false;
            if (SetState(state, true)) return true;
            Debug.LogWarning("[PRC] " + name + ": the server returned no robot state for the joint values.", this);
            return false;
        }

        /// <summary>
        /// Poses the robot as a state of the server has it: the link poses, joint values and
        /// nothing computed here. Pass <paramref name="teleport"/> for a jump (a new task, a
        /// scrub) so that a physics body does not sweep through the scene.
        /// </summary>
        public bool SetState(PrcRobotState state, bool teleport = false)
        {
            if (links.Count == 0 || state == null || state.RobotTransformations == null || state.RobotTransformations.Length == 0) return false;
            float[] values = state.AxisPosition != null ? state.AxisPosition.AxisValues : null;
            if (values != null)
            {
                if (AxisValues.Length != values.Length) AxisValues = new float[values.Length];
                Array.Copy(values, AxisValues, values.Length);
            }
            ApplyLinkMatrices(state.RobotTransformations[0], teleport);
            return true;
        }

        /// <summary>One PRC matrix per link: where the link's mesh goes from where it is stored.</summary>
        void ApplyLinkMatrices(IReadOnlyList<N.Matrix4x4> matrices, bool teleport)
        {
            int count = Math.Min(matrices.Count, links.Count);
            for (int i = 0; i < count; i++)
            {
                Pose pose = PrcConvert.ToUnityPose(matrices[i]);
                targetPoses[i] = pose;
                if (!ExternallyDriven)
                {
                    links[i].localPosition = pose.position;
                    links[i].localRotation = pose.rotation;
                }
            }
            if (teleport) TeleportPending = true;
        }

        /// <summary>Tints the links of flagged axes. One flag per axis; null clears all.</summary>
        public void SetAlarms(bool[] axisAlarms)
        {
            if (block == null) block = new MaterialPropertyBlock();
            for (int i = 0; i < links.Count; i++)
            {
                // Link 0 is the base; axis n moves link n.
                bool alarm = axisAlarms != null && i >= 1 && i - 1 < axisAlarms.Length && axisAlarms[i - 1];
                if (alarm == shownAlarms[i]) continue;
                shownAlarms[i] = alarm;
                foreach (Renderer renderer in linkRenderers[i])
                {
                    if (alarm)
                    {
                        block.SetColor(BaseColorId, alarmColor);
                        renderer.SetPropertyBlock(block);
                    }
                    else
                    {
                        renderer.SetPropertyBlock(null);
                    }
                }
            }
        }
    }
}
