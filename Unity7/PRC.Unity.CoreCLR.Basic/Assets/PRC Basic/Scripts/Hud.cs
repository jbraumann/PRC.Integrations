using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace PrcBasic
{
    /// <summary>
    /// The panel: robot choice, what the server reports about the toolpath, and the playback
    /// controls. It only shows things and reports clicks; BasicApp decides what they do.
    /// Its look is UI/Hud.uss, which the panel's theme (UI/RuntimeTheme.tss) imports.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class Hud : MonoBehaviour
    {
        public Toolpath toolpath;
        public OrbitCamera orbitCamera;
        public PointHandles points;

        public enum Status { Busy, Ok, Error }

        public event Action<int> RobotChosen;
        public event Action<float> PositionChosen;
        public event Action PlayClicked;

        /// <summary>The slider's value: where in the simulation the robot is shown, 0 to 1.</summary>
        public float Position => slider.value;

        VisualElement root, statusDot;
        Label statusLabel, validValue, timeValue, responseValue;
        DropdownField robots;
        Slider slider;
        Button play;

        void OnEnable()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            root.AddToClassList("hud");
            root.pickingMode = PickingMode.Ignore;

            var panel = new VisualElement();
            panel.AddToClassList("panel");
            root.Add(panel);

            panel.Add(Title("PRC BASIC"));
            panel.Add(Text("Parametric Robot Control  ×  Unity", "subtitle"));

            var status = Row();
            statusDot = new VisualElement();
            statusDot.AddToClassList("dot");
            status.Add(statusDot);
            statusLabel = Text("", "status");
            status.Add(statusLabel);
            panel.Add(status);

            panel.Add(Text("ROBOT", "section"));
            robots = new DropdownField();
            robots.RegisterValueChangedCallback(_ => RobotChosen?.Invoke(robots.index));
            panel.Add(robots);

            panel.Add(Text("SIMULATION (PRC)", "section"));
            validValue = Stat(panel, "Toolpath");
            timeValue = Stat(panel, "Cycle time");
            responseValue = Stat(panel, "Response");
            var legend = Row();
            legend.AddToClassList("legend");
            legend.Add(Swatch("PTP", toolpath.ptpColor));
            legend.Add(Swatch("LIN", toolpath.linColor));
            legend.Add(Swatch("out of reach / collision", toolpath.alarmColor));
            panel.Add(legend);

            panel.Add(Text("PLAYBACK", "section"));
            var playback = Row();
            play = new Button(() => PlayClicked?.Invoke()) { text = "Play" };
            play.AddToClassList("play");
            playback.Add(play);
            slider = new Slider(0f, 1f);
            slider.AddToClassList("slider");
            slider.RegisterValueChangedCallback(e => PositionChosen?.Invoke(e.newValue));
            playback.Add(slider);
            panel.Add(playback);

            panel.Add(Text("Drag a point to move it, with Shift up and down.\nRight mouse button: orbit. Wheel: zoom. Middle button: pan.", "hint"));
        }

        // ------------------------------------------------------------------ what BasicApp shows

        public void SetStatus(string text, Status kind)
        {
            statusLabel.text = text;
            statusDot.EnableInClassList("ok", kind == Status.Ok);
            statusDot.EnableInClassList("error", kind == Status.Error);
        }

        public void SetRobots(List<string> names, int selected)
        {
            robots.choices = names;
            robots.SetValueWithoutNotify(names[selected]);
        }

        public void SetResult(bool valid, float seconds, double milliseconds)
        {
            validValue.text = valid ? "reachable" : "not reachable";
            validValue.EnableInClassList("bad", !valid);
            timeValue.text = seconds.ToString("F1", CultureInfo.InvariantCulture) + " s";
            responseValue.text = milliseconds.ToString("F0", CultureInfo.InvariantCulture) + " ms";
        }

        /// <summary>Moves the slider without reporting it as the user's choice.</summary>
        public void SetPosition(float position)
        {
            slider.SetValueWithoutNotify(position);
        }

        public void SetPlaying(bool playing)
        {
            play.text = playing ? "Pause" : "Play";
        }

        // ------------------------------------------------------------------ building blocks

        /// <summary>The title, each letter a colour of the toolpath's gradient.</summary>
        VisualElement Title(string title)
        {
            var row = Row();
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(toolpath.linColor, 0f), new GradientColorKey(toolpath.ptpColor, 0.5f), new GradientColorKey(new Color(1f, 0.35f, 0.7f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            for (int i = 0; i < title.Length; i++)
            {
                if (title[i] == ' ')
                {
                    var gap = new VisualElement(); // a label holding only a space has no width
                    gap.AddToClassList("title-gap");
                    row.Add(gap);
                    continue;
                }
                Label letter = Text(title[i].ToString(), "title");
                Color color = gradient.Evaluate(i / (float)(title.Length - 1));
                letter.style.color = color;
                letter.style.textShadow = new TextShadow { blurRadius = 8f, color = new Color(color.r, color.g, color.b, 0.8f) };
                row.Add(letter);
            }
            return row;
        }

        static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList("row");
            return row;
        }

        static Label Text(string text, string className)
        {
            var label = new Label(text);
            label.AddToClassList(className);
            return label;
        }

        static Label Stat(VisualElement parent, string caption)
        {
            VisualElement row = Row();
            row.AddToClassList("stat");
            row.Add(Text(caption, "stat-label"));
            Label value = Text("–", "stat-value");
            row.Add(value);
            parent.Add(row);
            return value;
        }

        static VisualElement Swatch(string caption, Color color)
        {
            VisualElement entry = Row();
            var swatch = new VisualElement();
            swatch.AddToClassList("swatch");
            swatch.style.backgroundColor = color;
            entry.Add(swatch);
            entry.Add(Text(caption, "legend-text"));
            return entry;
        }

        // ------------------------------------------------------------------ input

        /// <summary>Keeps the camera and the points from reacting to the mouse over the panel.</summary>
        void Update()
        {
            Mouse mouse = Mouse.current;
            bool over = false;
            if (mouse != null && root.panel != null)
            {
                Vector2 screen = mouse.position.ReadValue();
                Vector2 position = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
                over = root.panel.Pick(position) != null;
            }
            orbitCamera.InputBlocked = over;
            points.InputBlocked = over;
        }
    }
}
