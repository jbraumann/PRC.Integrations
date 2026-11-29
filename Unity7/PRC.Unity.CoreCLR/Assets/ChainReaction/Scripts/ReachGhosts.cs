using System.Collections.Generic;
using PRC.Unity;
using UnityEngine;

namespace ChainReaction
{
    /// <summary>
    /// The planned dominoes as translucent outlines, each tinted by what PRC found for it:
    /// reachable, near a singularity, colliding or out of reach.
    /// </summary>
    public class ReachGhosts : MonoBehaviour
    {
        public Material material;

        [ColorUsage(true, true)] public Color pending = new Color(0.5f, 0.55f, 0.6f, 0.25f);
        [ColorUsage(true, true)] public Color reachable = new Color(0.25f, 0.9f, 1f, 0.45f);
        [ColorUsage(true, true)] public Color singular = new Color(1f, 0.7f, 0.1f, 0.6f);
        [ColorUsage(true, true)] public Color colliding = new Color(1f, 0.25f, 0.9f, 0.7f);
        [ColorUsage(true, true)] public Color outOfReach = new Color(1f, 0.12f, 0.1f, 0.7f);

        readonly List<Renderer> ghosts = new List<Renderer>();
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        MaterialPropertyBlock block;
        Mesh cube;

        public Color ColorOf(PrcVerdict verdict)
        {
            switch (verdict)
            {
                case PrcVerdict.Ok: return reachable;
                case PrcVerdict.Singularity: return singular;
                case PrcVerdict.Collision: return colliding;
                case PrcVerdict.OutOfReach: return outOfReach;
                default: return pending;
            }
        }

        /// <summary>Places one ghost per pose; ghosts beyond the list are hidden.</summary>
        public void Layout(IReadOnlyList<DominoPose> poses, DominoShape shape)
        {
            if (block == null) block = new MaterialPropertyBlock();
            Vector3 scale = new Vector3(shape.width, shape.height, shape.thickness);
            for (int i = 0; i < poses.Count; i++)
            {
                if (i == ghosts.Count) ghosts.Add(CreateGhost());
                Transform t = ghosts[i].transform;
                t.SetPositionAndRotation(
                    poses[i].position + Vector3.up * (shape.height * 0.5f),
                    Quaternion.LookRotation(poses[i].tangent, Vector3.up));
                t.localScale = scale;
                ghosts[i].enabled = true;
            }
            for (int i = poses.Count; i < ghosts.Count; i++) ghosts[i].enabled = false;
        }

        public void SetVerdict(int index, PrcVerdict verdict)
        {
            if (index < 0 || index >= ghosts.Count) return;
            block.SetColor(BaseColorId, ColorOf(verdict));
            ghosts[index].SetPropertyBlock(block);
        }

        public void SetVisible(int index, bool visible)
        {
            if (index >= 0 && index < ghosts.Count) ghosts[index].enabled = visible;
        }

        Renderer CreateGhost()
        {
            if (cube == null)
            {
                GameObject template = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube = template.GetComponent<MeshFilter>().sharedMesh;
                Destroy(template);
            }
            var ghost = new GameObject("Ghost");
            ghost.transform.SetParent(transform, false);
            ghost.AddComponent<MeshFilter>().sharedMesh = cube;
            var renderer = ghost.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }
    }
}
