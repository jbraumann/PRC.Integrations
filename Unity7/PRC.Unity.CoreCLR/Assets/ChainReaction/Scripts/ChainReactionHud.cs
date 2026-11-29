using System;
using System.Collections.Generic;
using System.Globalization;
using PRC.Unity;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ChainReaction
{
    /// <summary>
    /// The demo's interface, built with UI Toolkit: the controls and PRC's numbers on the
    /// left, the generated robot program on the right, folded away until asked for.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class ChainReactionHud : MonoBehaviour
    {
        public ChainReactionDirector director;
        public OrbitCamera orbitCamera;
        public PointerInteraction pointer;
        public StyleSheet styleSheet;

        [Tooltip("Font of the whole HUD. Its atlas is filled once when the HUD starts: text was seen scrambled for a whole play session in Unity 7000.0.0a22, and a font that adds glyphs while text is on screen is the suspect.")]
        public UnityEngine.TextCore.Text.FontAsset font;

        [Tooltip("Show the generated program when the demo starts.")]
        public bool programExpanded;

        [Tooltip("Lines of program text per label. UI Toolkit limits how much text one label can draw.")]
        public int linesPerBlock = 40;

        [Header("Title")]
        public string title = "CHAIN REACTION";

        [Tooltip("How fast the colours of the run travel along the title, in title lengths per second. Zero keeps them still.")]
        public float titleFlow = 0.12f;

        [Tooltip("Blur radius of the glow behind each letter, in pixels. Zero turns it off.")]
        public float titleGlow = 9f;

        VisualElement root;
        Label statusLabel, messageLabel, dominoValue, reachValue, timeValue, tripValue, poseValue, codeTitle, codeInfo, speedLabel, hintLabel;
        VisualElement statusDot, progressFill, codeContent, legend, programPanel;
        ScrollView codeScroll;
        Button buildButton, toppleButton, resetButton, saveButton, expandButton;
        Slider speedSlider;
        readonly List<Button> robotButtons = new List<Button>();
        readonly List<Label> titleLetters = new List<Label>();
        float nextRefresh;
        bool codeDirty = true;

        void OnEnable()
        {
            root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            if (styleSheet != null) root.styleSheets.Add(styleSheet);
            if (font != null)
            {
                // Put every glyph into the font's atlas before the first text is drawn, in
                // one go, so that the atlas does not change under text that is on screen.
                font.TryAddCharacters(HudCharacters(), out _);
                root.style.unityFontDefinition = new StyleFontDefinition(font);
            }
            root.pickingMode = PickingMode.Ignore;
            root.AddToClassList("hud-root");
            BuildControls();
            BuildProgramPanel();
            director.ProgramChanged += OnProgramChanged;
        }

        void OnDisable()
        {
            if (director != null) director.ProgramChanged -= OnProgramChanged;
            robotButtons.Clear();
            titleLetters.Clear();
            if (runColours != null) Destroy(runColours);
            runColours = null;
        }

        void OnProgramChanged()
        {
            codeDirty = true;
        }

        /// <summary>Basic Latin, Latin-1 and the few other characters the HUD and a robot program use.</summary>
        public static string HudCharacters()
        {
            var characters = new System.Text.StringBuilder();
            for (char c = ' '; c <= '~'; c++) characters.Append(c);
            for (char c = ' '; c <= 'ÿ'; c++) characters.Append(c);
            characters.Append("–—…•’“”€");
            return characters.ToString();
        }

        // ------------------------------------------------------------------ layout

        void BuildControls()
        {
            VisualElement panel = Panel("panel-left");
            // The title, letter by letter, so that each letter has a colour of the run.
            VisualElement titleRow = Row("title-row");
            foreach (char character in title)
            {
                if (character == ' ')
                {
                    var gap = new VisualElement();
                    gap.AddToClassList("title-gap");
                    titleRow.Add(gap);
                    continue;
                }
                Label letter = Text(character.ToString(), "title-letter");
                titleLetters.Add(letter);
                titleRow.Add(letter);
            }
            panel.Add(titleRow);
            var rule = new VisualElement();
            rule.AddToClassList("title-rule");
            rule.style.backgroundImage = new StyleBackground(RunColours(64));
            panel.Add(rule);
            ColourTitle();
            panel.Add(Text("Parametric Robot Control  ×  Unity", "subtitle"));

            VisualElement status = Row("status-row");
            statusDot = new VisualElement();
            statusDot.AddToClassList("status-dot");
            status.Add(statusDot);
            statusLabel = Text("", "status-text");
            status.Add(statusLabel);
            panel.Add(status);
            messageLabel = Text("", "message");
            panel.Add(messageLabel);

            panel.Add(Text("ROBOT", "section"));
            VisualElement robots = Row("button-grid");
            for (int i = 0; i < director.robots.Count; i++)
            {
                int index = i;
                var button = new Button(() => director.SelectRobot(index)) { text = director.robots[i].label };
                button.AddToClassList("chip");
                robotButtons.Add(button);
                robots.Add(button);
            }
            panel.Add(robots);

            panel.Add(Text("SIMULATION (PRC)", "section"));
            dominoValue = Stat(panel, "Dominoes");
            reachValue = Stat(panel, "Reachable");
            timeValue = Stat(panel, "Cycle time");
            tripValue = Stat(panel, "Response (check / program)");
            poseValue = Stat(panel, "Robot pose");

            // The colours of the planned dominoes. Only shown while planning: the placed
            // dominoes have colours of their own, which mean nothing.
            legend = Row("legend");
            legend.Add(LegendEntry("reachable", director.ghosts.reachable));
            legend.Add(LegendEntry("singular", director.ghosts.singular));
            legend.Add(LegendEntry("collision", director.ghosts.colliding));
            legend.Add(LegendEntry("out of reach", director.ghosts.outOfReach));
            panel.Add(legend);

            panel.Add(Text("RUN", "section"));
            VisualElement speedRow = Row("speed-row");
            speedLabel = Text("", "stat-label");
            speedRow.Add(speedLabel);
            speedSlider = new Slider(1f, 20f) { value = director.buildSpeed };
            speedSlider.AddToClassList("speed-slider");
            speedSlider.RegisterValueChangedCallback(e => director.SetBuildSpeed(e.newValue));
            speedRow.Add(speedSlider);
            panel.Add(speedRow);

            VisualElement actions = Row("actions");
            buildButton = Action(actions, "Build", director.Build, "primary");
            toppleButton = Action(actions, "Topple", director.Topple, "danger");
            resetButton = Action(actions, "Reset", director.ResetScene, null);
            panel.Add(actions);

            var track = new VisualElement();
            track.AddToClassList("progress-track");
            progressFill = new VisualElement();
            progressFill.AddToClassList("progress-fill");
            track.Add(progressFill);
            panel.Add(track);

            hintLabel = Text("", "hint");
            panel.Add(hintLabel);
            root.Add(panel);
        }

        void BuildProgramPanel()
        {
            programPanel = Panel("panel-right");
            VisualElement header = Row("code-header");
            codeTitle = Text("Generated program", "code-title");
            header.Add(codeTitle);
            VisualElement buttons = Row("code-buttons");
            saveButton = new Button(Save) { text = "Save" };
            saveButton.AddToClassList("chip");
            buttons.Add(saveButton);
            expandButton = new Button(() => SetProgramExpanded(!programExpanded));
            expandButton.AddToClassList("chip");
            buttons.Add(expandButton);
            header.Add(buttons);
            programPanel.Add(header);
            codeInfo = Text("", "code-info");
            programPanel.Add(codeInfo);

            codeScroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            codeScroll.AddToClassList("code-scroll");
            codeContent = codeScroll.contentContainer;
            programPanel.Add(codeScroll);
            root.Add(programPanel);
            SetProgramExpanded(programExpanded);
        }

        /// <summary>Unfolds the program panel to the full height of the screen, or folds it to its header.</summary>
        public void SetProgramExpanded(bool expanded)
        {
            programExpanded = expanded;
            programPanel.EnableInClassList("collapsed", !expanded);
            expandButton.text = expanded ? "Hide" : "Show";
            DisplayStyle shown = expanded ? DisplayStyle.Flex : DisplayStyle.None;
            codeScroll.style.display = shown;
            codeInfo.style.display = shown;
            saveButton.style.display = shown;
            codeDirty = true;
        }

        /// <summary>The colour of the run at <paramref name="u"/> (0 its first domino, 1 its last), for text on a dark panel.</summary>
        Color RunColour(float u)
        {
            Color colour = director.dominoColors != null ? director.dominoColors.Evaluate(Mathf.Clamp01(u)) : Color.white;
            colour = Color.Lerp(colour, Color.white, 0.12f);
            colour.a = 1f;
            return colour;
        }

        /// <summary>The colours of the run from left to right, as a texture one pixel high.</summary>
        Texture2D RunColours(int width)
        {
            if (runColours != null) return runColours;
            runColours = new Texture2D(width, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int x = 0; x < width; x++) runColours.SetPixel(x, 0, RunColour(x / (float)(width - 1)));
            runColours.Apply();
            return runColours;
        }

        Texture2D runColours;

        /// <summary>Gives each letter of the title its colour; the colours travel along it, there and back.</summary>
        void ColourTitle()
        {
            int count = titleLetters.Count;
            float shift = Time.unscaledTime * titleFlow;
            for (int i = 0; i < count; i++)
            {
                float along = count > 1 ? i / (float)(count - 1) : 0f;
                Color colour = RunColour(Mathf.PingPong(along + shift, 1f));
                titleLetters[i].style.color = colour;
                if (titleGlow > 0f)
                {
                    colour.a = 0.85f;
                    titleLetters[i].style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = titleGlow, color = colour };
                }
            }
        }

        VisualElement Panel(string className)
        {
            var panel = new VisualElement { pickingMode = PickingMode.Position };
            panel.AddToClassList("panel");
            panel.AddToClassList(className);
            return panel;
        }

        static VisualElement Row(string className)
        {
            var row = new VisualElement();
            row.AddToClassList("row");
            row.AddToClassList(className);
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
            VisualElement row = Row("stat");
            row.Add(Text(caption, "stat-label"));
            Label value = Text("–", "stat-value");
            row.Add(value);
            parent.Add(row);
            return value;
        }

        static VisualElement LegendEntry(string caption, Color color)
        {
            VisualElement entry = Row("legend-entry");
            var swatch = new VisualElement();
            swatch.AddToClassList("swatch");
            Color opaque = color;
            float peak = Mathf.Max(1f, opaque.maxColorComponent);
            swatch.style.backgroundColor = new Color(opaque.r / peak, opaque.g / peak, opaque.b / peak, 1f);
            entry.Add(swatch);
            entry.Add(Text(caption, "legend-text"));
            return entry;
        }

        static Button Action(VisualElement parent, string text, System.Action action, string className)
        {
            var button = new Button(action) { text = text };
            button.AddToClassList("action");
            if (className != null) button.AddToClassList(className);
            parent.Add(button);
            return button;
        }

        // ------------------------------------------------------------------ refresh

        void Update()
        {
            BlockSceneInput();
            if (titleFlow != 0f) ColourTitle();
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;

            DemoState state = director.State;
            PrcRobot robot = director.robot;
            CultureInfo invariant = CultureInfo.InvariantCulture;

            statusLabel.text = StatusText(state, robot);
            statusDot.EnableInClassList("ok", robot.IsReady);
            statusDot.EnableInClassList("bad", robot.Status == PrcRobotStatus.Failed);
            messageLabel.text = director.Message;
            messageLabel.style.display = string.IsNullOrEmpty(director.Message) ? DisplayStyle.None : DisplayStyle.Flex;

            bool idle = state != DemoState.Building && state != DemoState.Toppling;
            for (int i = 0; i < robotButtons.Count; i++)
            {
                robotButtons[i].EnableInClassList("selected", i == director.robotIndex);
                robotButtons[i].SetEnabled(idle);
            }

            dominoValue.text = director.DominoCount.ToString(invariant);
            reachValue.text = director.PlaceableCount + " of " + director.DominoCount;
            PrcPlan program = director.Program;
            timeValue.text = program != null && director.ProgramIsCurrent ? FormatTime(program.Result.Time) : "…";
            tripValue.text = director.ReachMilliseconds.ToString("F0", invariant) + " ms / "
                + (program != null ? director.ProgramMilliseconds.ToString("F0", invariant) + " ms" : "…");
            poseValue.text = director.playback.StateCount > 0 ? "server, " + director.playback.StateMilliseconds.ToString("F1", invariant) + " ms" : "server";
            legend.style.display = state == DemoState.Design ? DisplayStyle.Flex : DisplayStyle.None;

            speedLabel.text = "Build speed  " + director.buildSpeed.ToString("F0", invariant) + "×";
            buildButton.SetEnabled(director.CanBuild);
            toppleButton.SetEnabled(state == DemoState.Standing);
            toppleButton.EnableInClassList("armed", state == DemoState.Standing);
            resetButton.SetEnabled(state != DemoState.Connecting);

            float progress = director.playback.Duration > 0f ? director.playback.Time / director.playback.Duration : 0f;
            progressFill.style.width = Length.Percent(progress * 100f);
            hintLabel.text = HintText(state);

            if (codeDirty) RefreshCode();
            if (programExpanded && !idle) FollowCode(progress);
        }

        static string StatusText(DemoState state, PrcRobot robot)
        {
            if (!robot.IsReady) return robot.Status == PrcRobotStatus.Failed ? "No PRC Server" : robot.StatusMessage;
            switch (state)
            {
                case DemoState.Design: return "Connected";
                case DemoState.Building: return "Building";
                case DemoState.Standing: return "Built";
                case DemoState.Toppling: return "Toppling";
                case DemoState.Done: return "Finished";
                default: return robot.StatusMessage;
            }
        }

        string HintText(DemoState state)
        {
            switch (state)
            {
                case DemoState.Design:
                    return "Drag a handle to edit the curve.\nRight mouse button: orbit. Wheel: zoom. Middle button: pan.";
                case DemoState.Building:
                    return "The gripper follows the program's digital output.\nLeft mouse button: drag a domino.";
                case DemoState.Standing:
                    return director.PushReachable ? "Next motion: the push against the first domino." : "The push position is out of reach. Topple tips the first domino without the robot.";
                case DemoState.Done:
                    return director.FallenCount + " of " + director.PlacedCount + " dominoes fell.";
                default:
                    return "";
            }
        }

        static string FormatTime(float seconds)
        {
            int total = Mathf.RoundToInt(seconds);
            return (total / 60).ToString(CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture) + " min";
        }

        // ------------------------------------------------------------------ program text

        void RefreshCode()
        {
            codeDirty = false;
            codeContent.Clear();
            PrcPlan program = director.Program;
            codeTitle.text = "Generated program  ·  " + director.Robot.language;
            bool hasCode = program != null && !string.IsNullOrEmpty(program.Result.Code);
            saveButton.SetEnabled(hasCode);
            if (!hasCode)
            {
                codeInfo.text = director.robot.IsReady ? "No program." : "";
                return;
            }
            if (!programExpanded) return; // the text is only laid out while it is shown

            CultureInfo invariant = CultureInfo.InvariantCulture;
            string[] lines = program.Result.Code.Replace("\r\n", "\n").Split('\n');
            codeInfo.text = lines.Length.ToString(invariant) + " lines  ·  " + program.Trajectory.SampleCount.ToString(invariant)
                + " samples  ·  " + director.ProgramMilliseconds.ToString("F0", invariant) + " ms";
            var block = new System.Text.StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                block.Append(lines[i]);
                bool last = i == lines.Length - 1;
                if ((i + 1) % linesPerBlock == 0 || last)
                {
                    codeContent.Add(Text(block.ToString(), "code"));
                    block.Clear();
                }
                else
                {
                    block.Append('\n');
                }
            }
        }

        /// <summary>Scrolls the program along with the playback: the program runs top to bottom.</summary>
        void FollowCode(float progress)
        {
            float range = codeContent.layout.height - codeScroll.contentViewport.layout.height;
            if (range > 0f) codeScroll.scrollOffset = new Vector2(0f, range * Mathf.Clamp01(progress));
        }

        void Save()
        {
            string folder = director.SaveProgram();
            if (folder != null) codeInfo.text = "Saved to " + folder;
        }

        // ------------------------------------------------------------------ input

        /// <summary>Keeps the camera and the scene pointer from reacting to clicks on the panels.</summary>
        void BlockSceneInput()
        {
            bool over = false;
            Mouse mouse = Mouse.current;
            if (mouse != null && root.panel != null)
            {
                Vector2 screen = mouse.position.ReadValue();
                Vector2 panelPosition = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
                over = root.panel.Pick(panelPosition) != null;
            }
            if (orbitCamera != null) orbitCamera.InputBlocked = over;
            if (pointer != null) pointer.InputBlocked = over;
        }
    }
}
