using UnityEngine;
using PrcPolyMesh = PRC.Core.Geometry.PolyMesh;

namespace PRC.Unity
{
    /// <summary>
    /// Marks a scene object as an obstacle for PRC's collision check. Its meshes are sent with
    /// SetupRobot, in the robot cell's coordinates as they are at that moment: PRC's collision
    /// geometry is part of the setup, so an obstacle that moves needs a new setup.
    ///
    /// PRC checks each mesh as the convex hull of its vertices. Build concave obstacles from
    /// several convex parts.
    /// </summary>
    public class PrcCollisionObject : MonoBehaviour
    {
        public PrcPolyMesh ToPrcPolyMesh(Transform cell)
        {
            return PrcConvert.ToPrcPolyMesh(gameObject, cell, true, name);
        }
    }
}
