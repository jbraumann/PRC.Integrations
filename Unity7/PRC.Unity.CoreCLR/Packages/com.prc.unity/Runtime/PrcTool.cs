using UnityEngine;
using PrcCartesianPosition = PRC.Core.Primitives.CartesianPosition;

namespace PRC.Unity
{
    /// <summary>
    /// A robot tool, authored as a GameObject. This object's own transform is the robot's
    /// flange frame: model the tool below it as it sits on the flange (in Unity terms the
    /// flange's outward axis, PRC's Z, is this transform's up). After the robot is set up the
    /// view parents this object to the flange, so it moves with the robot.
    ///
    /// Sent to PRC with SetupRobot: the TCP, and optionally the meshes, which PRC then uses
    /// for its own viewport and for collision checking.
    /// </summary>
    public class PrcTool : MonoBehaviour
    {
        [Tooltip("Key in the robot's tool dictionary. Motion groups name the tool by it.")]
        public string toolId = "1";

        [Tooltip("The tool centre point: a child of this object. Its up axis is the tool's Z, the approach direction.")]
        public Transform tcp;

        [Tooltip("Send the meshes below this object to PRC as the tool's geometry.")]
        public bool sendGeometry = true;

        [Tooltip("Also send each mesh as a collision hull. PRC treats a hull as the convex hull of its vertices.")]
        public bool useMeshesAsCollisionHulls = true;

        public PRC.Core.Classes.Tool ToPrcTool()
        {
            var tool = new PRC.Core.Classes.Tool { ToolID = toolId };
            if (tcp != null)
                tool.TCP = new PrcCartesianPosition(PrcConvert.ToPrcMatrix(tcp, transform));
            if (sendGeometry)
                tool.ToolGeometry = PrcConvert.ToPrcPolyMesh(gameObject, transform, useMeshesAsCollisionHulls, name);
            return tool;
        }
    }
}
