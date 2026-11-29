using System.Collections.Generic;
using UnityEngine;
using PrcMesh = PRC.Core.Geometry.Mesh;
using PrcPolyMesh = PRC.Core.Geometry.PolyMesh;

namespace PRC.Unity
{
    /// <summary>
    /// Lets a PRC robot take part in Unity's physics. Every link becomes a kinematic rigidbody
    /// with convex colliders made from the collision hulls the server sends with the robot's
    /// meshes, the same hulls PRC's own collision check uses. The links are then moved in the physics step,
    /// so what they touch is pushed with the right velocity.
    ///
    /// Colliders of a tool are the tool's own: add them to the PrcTool's objects.
    /// </summary>
    [RequireComponent(typeof(PrcRobotView))]
    [AddComponentMenu("PRC/PRC Physics Body")]
    public class PrcPhysicsBody : MonoBehaviour
    {
        public PhysicsMaterial material;

        [Tooltip("Layer of the link objects. -1 keeps this object's layer.")]
        public int layer = -1;

        public RigidbodyInterpolation interpolation = RigidbodyInterpolation.Interpolate;

        [Tooltip("Discrete by default: the speculative mode widens a fast link's contact region by its speed and then pushes objects the link only passes close to.")]
        public CollisionDetectionMode collisionDetection = CollisionDetectionMode.Discrete;

        readonly List<Rigidbody> bodies = new List<Rigidbody>();
        readonly List<Object> owned = new List<Object>();
        PrcRobotView view;

        void OnEnable()
        {
            view = GetComponent<PrcRobotView>();
            view.Built += OnBuilt;
            view.ExternallyDriven = true;
            if (view.Links.Count > 0) OnBuilt(view);
        }

        void OnDisable()
        {
            view.Built -= OnBuilt;
            view.ExternallyDriven = false;
        }

        void OnDestroy()
        {
            foreach (Object item in owned)
                if (item != null) Destroy(item);
        }

        void OnBuilt(PrcRobotView _)
        {
            bodies.Clear();
            PrcPolyMesh[] geometry = view.Robot.Model.Geometry;
            for (int i = 0; i < view.Links.Count; i++)
            {
                Transform link = view.Links[i];
                SetLayer(link);

                if (i < geometry.Length)
                {
                    for (int h = 0; h < geometry[i].CollisionConvexHull.Count; h++)
                    {
                        PrcMesh hull = geometry[i].CollisionConvexHull[h];
                        if (hull.Vertices.Count < 4) continue;
                        Mesh mesh = PrcConvert.ToUnityColliderMesh(hull, link.name + " hull " + h);
                        owned.Add(mesh);
                        var holder = new GameObject("Hull " + h);
                        holder.transform.SetParent(link, false);
                        holder.layer = link.gameObject.layer;
                        var collider = holder.AddComponent<MeshCollider>();
                        collider.convex = true;
                        collider.sharedMesh = mesh;
                        collider.sharedMaterial = material;
                    }
                }

                var body = link.gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
                body.interpolation = interpolation;
                body.collisionDetectionMode = collisionDetection;
                bodies.Add(body);
            }
            Snap();
        }

        void SetLayer(Transform link)
        {
            int target = layer >= 0 ? layer : gameObject.layer;
            foreach (Transform child in link.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = target;
        }

        void FixedUpdate()
        {
            // The view destroys the links when it rebuilds them; OnBuilt brings the new ones.
            if (bodies.Count > 0 && bodies[0] == null) bodies.Clear();
            if (bodies.Count == 0) return;
            if (view.TeleportPending)
            {
                Snap();
                return;
            }
            Transform cell = transform;
            for (int i = 0; i < bodies.Count; i++)
            {
                Pose pose = view.TargetPoses[i];
                bodies[i].MovePosition(cell.TransformPoint(pose.position));
                bodies[i].MoveRotation(cell.rotation * pose.rotation);
            }
        }

        /// <summary>Puts every link at its target at once, without sweeping there.</summary>
        void Snap()
        {
            Transform cell = transform;
            for (int i = 0; i < bodies.Count; i++)
            {
                Pose pose = view.TargetPoses[i];
                Vector3 position = cell.TransformPoint(pose.position);
                Quaternion rotation = cell.rotation * pose.rotation;
                bodies[i].transform.SetPositionAndRotation(position, rotation);
                bodies[i].position = position;
                bodies[i].rotation = rotation;
            }
            view.TeleportPending = false;
        }
    }
}
