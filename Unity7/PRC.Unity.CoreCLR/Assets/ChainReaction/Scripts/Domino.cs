using System;
using UnityEngine;

namespace ChainReaction
{
    /// <summary>Size and weight of the dominoes, and how far apart they stand.</summary>
    [Serializable]
    public class DominoShape
    {
        public float height = 0.08f;
        public float width = 0.04f;
        public float thickness = 0.012f;

        [Tooltip("Distance between two dominoes along the run, centre to centre.")]
        public float spacing = 0.045f;

        public float mass = 0.03f;
    }

    /// <summary>
    /// One domino. Its origin is the centre of the box; local Y is its height, X its width and
    /// Z its thickness, which is the direction of the run.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(BoxCollider))]
    public class Domino : MonoBehaviour
    {
        /// <summary>Position in the run.</summary>
        public int index;

        public Rigidbody Body { get; private set; }
        public BoxCollider Collider { get; private set; }
        public Renderer Visual { get; private set; }
        public float Height { get; private set; }

        /// <summary>Standing pose of the centre, as planned.</summary>
        public Pose StandingPose { get; set; }

        public static Domino Create(DominoShape shape, Material material, PhysicsMaterial physicsMaterial, Transform parent)
        {
            var root = new GameObject("Domino");
            root.transform.SetParent(parent, false);

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(visual.GetComponent<Collider>());
            visual.name = "Visual";
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = new Vector3(shape.width, shape.height, shape.thickness);
            var renderer = visual.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;

            var collider = root.AddComponent<BoxCollider>();
            collider.size = new Vector3(shape.width, shape.height, shape.thickness);
            collider.sharedMaterial = physicsMaterial;

            var body = root.AddComponent<Rigidbody>();
            body.mass = shape.mass;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            body.sleepThreshold = 0.002f;

            var domino = root.AddComponent<Domino>();
            domino.Body = body;
            domino.Collider = collider;
            domino.Visual = renderer;
            domino.Height = shape.height;
            return domino;
        }

        /// <summary>Holds the domino still at a pose, outside the physics simulation.</summary>
        public void Freeze(Pose pose, bool collide)
        {
            Body.isKinematic = true;
            Collider.enabled = collide;
            transform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        /// <summary>Hands the domino to the physics simulation at a pose, at rest.</summary>
        public void Free(Pose pose)
        {
            transform.SetPositionAndRotation(pose.position, pose.rotation);
            Collider.enabled = true;
            Body.isKinematic = false;
            // Through the rigidbody as well: a pose written to the transform alone can be lost
            // when the body changes from kinematic to dynamic in the same frame.
            Body.position = pose.position;
            Body.rotation = pose.rotation;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
        }

        /// <summary>How far the domino leans from upright, in degrees.</summary>
        public float Tilt => Vector3.Angle(transform.up, Vector3.up);
    }
}
