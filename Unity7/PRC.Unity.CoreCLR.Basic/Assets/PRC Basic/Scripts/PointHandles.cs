using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PrcBasic
{
    /// <summary>
    /// The points of the toolpath: the children of this object, in order. Drag one with the
    /// left mouse button; with Shift held it moves up and down instead.
    /// </summary>
    public class PointHandles : MonoBehaviour
    {
        public Camera viewCamera;

        [Tooltip("Lowest height of a point above the floor, in metres.")]
        public float minHeight = 0.02f;

        /// <summary>Set while the mouse is over the HUD.</summary>
        public bool InputBlocked { get; set; }

        /// <summary>A point was moved.</summary>
        public event Action Moved;

        Transform dragged;
        Plane plane;
        Vector3 grabOffset;
        bool vertical;

        public List<Vector3> Positions()
        {
            var positions = new List<Vector3>();
            foreach (Transform point in transform) positions.Add(point.position);
            return positions;
        }

        void Update()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            Ray ray = viewCamera.ScreenPointToRay(mouse.position.ReadValue());
            bool shift = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;

            if (mouse.leftButton.wasPressedThisFrame && !InputBlocked
                && Physics.Raycast(ray, out RaycastHit hit) && hit.transform.parent == transform)
            {
                dragged = hit.transform;
                Grab(ray, shift);
            }
            if (dragged == null) return;
            if (!mouse.leftButton.isPressed)
            {
                dragged = null;
                return;
            }

            if (shift != vertical) Grab(ray, shift);
            if (!plane.Raycast(ray, out float distance)) return;
            Vector3 target = ray.GetPoint(distance) + grabOffset;
            Vector3 position = dragged.position;
            if (vertical) position.y = target.y;
            else position = new Vector3(target.x, position.y, target.z);
            position.y = Mathf.Max(position.y, minHeight);

            if ((position - dragged.position).sqrMagnitude < 1e-8f) return;
            dragged.position = position;
            Moved?.Invoke();
        }

        /// <summary>
        /// The plane the dragged point moves in: level through the point, or upright and
        /// facing the camera while Shift is held.
        /// </summary>
        void Grab(Ray ray, bool upright)
        {
            vertical = upright;
            Vector3 facing = Vector3.ProjectOnPlane(-viewCamera.transform.forward, Vector3.up);
            plane = upright && facing.sqrMagnitude > 1e-6f ? new Plane(facing.normalized, dragged.position) : new Plane(Vector3.up, dragged.position);
            grabOffset = plane.Raycast(ray, out float distance) ? dragged.position - ray.GetPoint(distance) : Vector3.zero;
        }
    }
}
