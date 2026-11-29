using System.Collections.Generic;
using System.IO;
using PRC.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace ChainReaction.Editor
{
    /// <summary>
    /// Creates the demo scene and its assets from scratch: PRC > Chain Reaction > Create Demo
    /// Scene. Everything the scene contains is set up here, so this file doubles as a
    /// description of how the pieces are wired together.
    /// </summary>
    [global::Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ChainReactionSceneBuilder
    {
        public const string Root = "Assets/ChainReaction";
        public const string ScenePath = Root + "/Scenes/ChainReaction.unity";
        const string Materials = Root + "/Materials";

        static readonly Color Accent = new Color(0.25f, 0.88f, 1f);
        static readonly Color Fog = new Color(0.035f, 0.045f, 0.06f);
        const float FloorSize = 200f;
        static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();

        [MenuItem("PRC/Chain Reaction/Create Demo Scene")]
        public static void Create()
        {
            Directory.CreateDirectory(Materials);
            Directory.CreateDirectory(Root + "/Scenes");
            materials.Clear();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            BuildEnvironment();
            Camera camera = BuildCamera();
            BuildPostProcessing();

            // ---- the robot: generic PRC components only
            var robotObject = new GameObject("Robot");
            var robot = robotObject.AddComponent<PrcRobot>();
            robot.clientId = "Unity Chain Reaction";
            var view = robotObject.AddComponent<PrcRobotView>();
            view.linkMaterial = Lit("RobotLink", Color.white, 0.5f, 0.05f);
            robotObject.AddComponent<PrcPhysicsBody>();
            DominoGripper gripper = BuildGripper(robotObject.transform);

            var plate = Primitive(PrimitiveType.Cylinder, "Mounting Plate", robotObject.transform, new Vector3(0f, 0.004f, 0f), new Vector3(0.36f, 0.004f, 0.36f),
                Lit("DarkMetal", new Color(0.09f, 0.1f, 0.12f), 0.7f, 0.8f), false);
            plate.transform.SetParent(null, true);

            // ---- the task: dispenser, curve, director
            Transform pickPoint = BuildDispenser();
            // PRC checks the robot and its tool against the dispenser at every programmed point.
            robot.collisionObjects.AddRange(pickPoint.parent.GetComponentsInChildren<PrcCollisionObject>());
            robot.settingOverrides.Add(new PrcSetting { key = "CollisionChecking", value = "Check Programmed" });
            DominoPath path = BuildPath();

            var demo = new GameObject("Chain Reaction");
            var playback = demo.AddComponent<PrcPlayback>();
            playback.view = view;
            var ghosts = demo.AddComponent<ReachGhosts>();
            ghosts.material = Glow("Ghost", Color.white, true);
            var dominoRoot = new GameObject("Dominoes").transform;
            dominoRoot.SetParent(demo.transform, false);

            var director = demo.AddComponent<ChainReactionDirector>();
            director.robot = robot;
            director.robotView = view;
            director.playback = playback;
            director.path = path;
            director.gripper = gripper;
            director.ghosts = ghosts;
            director.pickPoint = pickPoint;
            director.dominoRoot = dominoRoot;
            director.dominoMaterial = Lit("Domino", Color.white, 0.78f, 0f);
            director.dominoPhysics = PhysicsAsset("Domino", 0.35f, 0.4f);
            director.dominoColors = RunGradient();
            director.robots = RobotOptions();

            var pointer = demo.AddComponent<PointerInteraction>();
            pointer.viewCamera = camera;
            pointer.director = director;
            pointer.path = path;

            var orbit = camera.GetComponent<OrbitCamera>();
            var cinematics = demo.AddComponent<ToppleCinematics>();
            cinematics.director = director;
            cinematics.orbit = orbit;

            BuildHud(director, orbit, pointer);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[Chain Reaction] Scene created at " + ScenePath);
        }

        // ------------------------------------------------------------------ robot tool

        /// <summary>
        /// A two-finger gripper. The object's own frame is the flange: Y points out of it.
        /// The PrcTool on it sends the TCP and these meshes to PRC.
        /// </summary>
        static DominoGripper BuildGripper(Transform robot)
        {
            Material metal = Lit("DarkMetal", new Color(0.09f, 0.1f, 0.12f), 0.7f, 0.8f);
            Material accent = Lit("Accent", new Color(0.02f, 0.05f, 0.06f), 0.8f, 0.2f, Accent * 1.5f);

            var root = new GameObject("Gripper");
            root.transform.SetParent(robot, false);
            Primitive(PrimitiveType.Cylinder, "Adapter", root.transform, new Vector3(0f, 0.01f, 0f), new Vector3(0.06f, 0.01f, 0.06f), metal, false);
            // The body keeps its collider: it is what pushes the first domino.
            Primitive(PrimitiveType.Cube, "Body", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.064f, 0.08f, 0.02f), metal, true);
            Primitive(PrimitiveType.Cube, "Light", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.066f, 0.006f, 0.022f), accent, false);
            GameObject left = Primitive(PrimitiveType.Cube, "Finger L", root.transform, new Vector3(-0.023f, 0.115f, 0f), new Vector3(0.005f, 0.03f, 0.014f), metal, false);
            GameObject right = Primitive(PrimitiveType.Cube, "Finger R", root.transform, new Vector3(0.023f, 0.115f, 0f), new Vector3(0.005f, 0.03f, 0.014f), metal, false);

            var tcp = new GameObject("TCP").transform;
            tcp.SetParent(root.transform, false);
            tcp.localPosition = new Vector3(0f, 0.10f, 0f);

            var tool = root.AddComponent<PrcTool>();
            tool.toolId = "1";
            tool.tcp = tcp;

            var gripper = root.AddComponent<DominoGripper>();
            gripper.tcp = tcp;
            gripper.fingers = new[] { left.transform, right.transform };
            return gripper;
        }

        // ------------------------------------------------------------------ task objects

        static Transform BuildDispenser()
        {
            var root = new GameObject("Dispenser");
            root.transform.position = new Vector3(0.4f, 0f, 0f);
            Material body = Lit("DarkMetal", new Color(0.09f, 0.1f, 0.12f), 0.7f, 0.8f);
            Material accent = Lit("Accent", new Color(0.02f, 0.05f, 0.06f), 0.8f, 0.2f, Accent * 1.5f);
            GameObject pedestal = Primitive(PrimitiveType.Cube, "Pedestal", root.transform, new Vector3(0f, 0.05f, 0f), new Vector3(0.11f, 0.1f, 0.11f), body, true);
            pedestal.AddComponent<PrcCollisionObject>();
            Primitive(PrimitiveType.Cube, "Rim", root.transform, new Vector3(0f, 0.096f, 0f), new Vector3(0.116f, 0.004f, 0.116f), accent, false);

            var pick = new GameObject("Pick Point").transform;
            pick.SetParent(root.transform, false);
            pick.localPosition = new Vector3(0f, 0.1f, 0f);
            return pick;
        }

        static DominoPath BuildPath()
        {
            var root = new GameObject("Domino Path");
            var path = root.AddComponent<DominoPath>();
            Material handleMaterial = Glow("Handle", Accent * 3f, false);
            for (int i = 0; i < 7; i++)
            {
                GameObject handle = Primitive(PrimitiveType.Sphere, "Handle " + (i + 1), root.transform, new Vector3(0f, 0.02f, 0f), Vector3.one * 0.04f, handleMaterial, false);
                handle.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                path.handles.Add(handle.transform);
            }
            path.ArrangeDefault(Vector3.zero);

            var line = root.AddComponent<LineRenderer>();
            line.sharedMaterial = Glow("PathLine", Accent * 0.9f, false);
            line.widthMultiplier = 0.004f;
            line.numCornerVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            root.AddComponent<DominoPathLine>().path = path;
            return path;
        }

        static List<RobotOption> RobotOptions()
        {
            return new List<RobotOption>
            {
                new RobotOption
                {
                    label = "KUKA LBR iisy 6-11", preset = "KUKA.KUKA_LBR611R1300", driver = "KUKA.KSS_KRL_Driver", language = "KRL",
                    homeAxes = new[] { 0f, -90f, 90f, 0f, 60f, 0f }, gripperOutput = "$OUT[1]",
                    // The LBR iisy runs iiQKA.OS 2.
                    settings = new List<PrcSetting> { new PrcSetting { key = "KSSVersion", value = "iiQKA.OS 2 (KSS >= 9.0)" } }
                },
                new RobotOption
                {
                    label = "UR10e", preset = "UR.UR_10e", driver = "UR.UR_Driver", language = "URScript",
                    homeAxes = new[] { 0f, -90f, -90f, -90f, 90f, 0f }, gripperOutput = "gripper_closed", posture = "010"
                },
                new RobotOption
                {
                    label = "ABB IRB 140", preset = "ABB.ABB_IRB140", driver = "ABB.ABB_RAPID_Driver", language = "RAPID",
                    homeAxes = new[] { 0f, 0f, 0f, 0f, 60f, 0f }, gripperOutput = "DO_Gripper"
                },
                new RobotOption
                {
                    label = "FANUC LR Mate 200iD", preset = "FANUC.FANUC_LRMate200iD", driver = "FANUC.FANUC_LS_Driver", language = "TP (LS)",
                    homeAxes = new[] { 0f, 0f, 0f, 0f, -60f, 0f }, gripperOutput = "DO[1]"
                }
            };
        }

        static Gradient RunGradient()
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.1f, 0.85f, 1f), 0f),
                    new GradientColorKey(new Color(0.45f, 0.4f, 1f), 0.35f),
                    new GradientColorKey(new Color(1f, 0.25f, 0.6f), 0.7f),
                    new GradientColorKey(new Color(1f, 0.6f, 0.1f), 1f)
                },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
            return gradient;
        }

        // ------------------------------------------------------------------ environment

        static void BuildEnvironment()
        {
            Material floorMaterial = Lit("Floor", new Color(0.55f, 0.58f, 0.62f), 0.5f, 0f);
            floorMaterial.SetTexture("_BaseMap", GridTexture());
            floorMaterial.SetTextureScale("_BaseMap", new Vector2(FloorSize, FloorSize));
            EditorUtility.SetDirty(floorMaterial);

            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            // Far larger than the fog reaches, so its edge is never in the picture.
            floor.transform.localScale = new Vector3(FloorSize / 10f, 1f, FloorSize / 10f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = floorMaterial;
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            // A thick slab instead of a mesh collider: thin, fast parts do not tunnel through it.
            var slab = floor.AddComponent<BoxCollider>();
            slab.center = new Vector3(0f, -0.5f, 0f);
            slab.size = new Vector3(10f, 1f, 10f);
            slab.sharedMaterial = PhysicsAsset("Floor", 0.5f, 0.6f);

            var sky = new Material(Shader.Find("Skybox/Procedural")) { name = "Sky" };
            sky.SetFloat("_SunDisk", 0f);
            sky.SetFloat("_AtmosphereThickness", 0.6f);
            sky.SetFloat("_Exposure", 0.22f);
            sky.SetColor("_SkyTint", new Color(0.25f, 0.4f, 0.65f));
            sky.SetColor("_GroundColor", new Color(0.03f, 0.035f, 0.045f));
            Save(sky, Materials + "/Sky.mat");
            RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>(Materials + "/Sky.mat");
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.16f, 0.2f, 0.27f);
            RenderSettings.ambientEquatorColor = new Color(0.09f, 0.1f, 0.13f);
            RenderSettings.ambientGroundColor = new Color(0.03f, 0.03f, 0.04f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Fog;
            RenderSettings.fogStartDistance = 5f;
            RenderSettings.fogEndDistance = 16f;

            var lights = new GameObject("Lights");
            Light key = AddLight(lights.transform, "Key", LightType.Directional, new Color(1f, 0.98f, 0.96f), 1.4f);
            key.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
            key.shadows = LightShadows.Soft;
            key.shadowStrength = 0.85f;

            Light cool = AddLight(lights.transform, "Rim Cool", LightType.Spot, new Color(0.3f, 0.8f, 1f), 14f);
            cool.transform.position = new Vector3(-2.2f, 2.4f, 2.2f);
            cool.transform.LookAt(new Vector3(0.2f, 0.4f, 0f));
            cool.range = 9f;
            cool.spotAngle = 55f;

            Light warm = AddLight(lights.transform, "Rim Warm", LightType.Spot, new Color(1f, 0.72f, 0.5f), 4f);
            warm.transform.position = new Vector3(2.6f, 1.6f, -2.4f);
            warm.transform.LookAt(new Vector3(0.2f, 0.3f, 0f));
            warm.range = 9f;
            warm.spotAngle = 60f;

            // Gives the glossy floor and the robot something to reflect.
            var probeObject = new GameObject("Reflection Probe");
            probeObject.transform.position = new Vector3(0f, 1.2f, 0f);
            var probe = probeObject.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.size = new Vector3(30f, 12f, 30f);
            probe.resolution = 256;
            probe.intensity = 1f;
        }

        static Light AddLight(Transform parent, string name, LightType type, Color color, float intensity)
        {
            var light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(parent, false);
            light.type = type;
            light.color = color;
            light.intensity = intensity;
            return light;
        }

        static Camera BuildCamera()
        {
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 38f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 80f;
            // The colour the floor fades into; the sky only lights the scene and its reflections.
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Fog;
            camera.allowHDR = true;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<OrbitCamera>();
            var data = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            return camera;
        }

        static void BuildPostProcessing()
        {
            string path = Root + "/Settings/ChainReactionVolume.asset";
            Directory.CreateDirectory(Root + "/Settings");
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            var bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.9f);
            bloom.scatter.Override(0.72f);
            var tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.Neutral);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.28f);
            vignette.smoothness.Override(0.45f);
            var grade = profile.Add<ColorAdjustments>(true);
            grade.postExposure.Override(0.35f);
            grade.contrast.Override(12f);
            grade.saturation.Override(8f);
            foreach (VolumeComponent component in profile.components) AssetDatabase.AddObjectToAsset(component, profile);
            EditorUtility.SetDirty(profile);

            var volume = new GameObject("Post Processing").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        static void BuildHud(ChainReactionDirector director, OrbitCamera orbit, PointerInteraction pointer)
        {
            string themePath = Root + "/UI/RuntimeTheme.tss";
            if (!File.Exists(themePath))
            {
                File.WriteAllText(themePath, "@import url(\"unity-theme://default\");\n");
                AssetDatabase.ImportAsset(themePath);
            }
            string settingsPath = Root + "/UI/HudPanelSettings.asset";
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(settingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(settings, settingsPath);
            }
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themePath);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;
            EditorUtility.SetDirty(settings);

            var hudObject = new GameObject("HUD");
            var document = hudObject.AddComponent<UIDocument>();
            document.panelSettings = settings;
            var hud = hudObject.AddComponent<ChainReactionHud>();
            hud.director = director;
            hud.orbitCamera = orbit;
            hud.pointer = pointer;
            hud.styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/UI/ChainReactionHud.uss");
            hud.font = HudFont();
        }

        /// <summary>
        /// A font asset of the HUD's own, made from Unity's built-in font. The HUD fills its
        /// atlas once at start (ChainReactionHud); Unity saves a dynamic font asset empty.
        /// </summary>
        static UnityEngine.TextCore.Text.FontAsset HudFont()
        {
            string path = Root + "/UI/HudFont.asset";
            AssetDatabase.DeleteAsset(path);
            Font source = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var font = UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(source, 44, 5,
                UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024,
                UnityEngine.TextCore.Text.AtlasPopulationMode.Dynamic, false);
            font.name = "HudFont";
            AssetDatabase.CreateAsset(font, path);
            font.material.name = "HudFont Material";
            AssetDatabase.AddObjectToAsset(font.material, font);
            foreach (Texture2D texture in font.atlasTextures)
            {
                texture.name = "HudFont Atlas";
                AssetDatabase.AddObjectToAsset(texture, font);
            }
            EditorUtility.SetDirty(font);
            return font;
        }

        // ------------------------------------------------------------------ assets

        static GameObject Primitive(PrimitiveType type, string name, Transform parent, Vector3 localPosition, Vector3 localScale, Material material, bool keepCollider)
        {
            GameObject item = GameObject.CreatePrimitive(type);
            item.name = name;
            item.transform.SetParent(parent, false);
            item.transform.localPosition = localPosition;
            item.transform.localScale = localScale;
            item.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!keepCollider) Object.DestroyImmediate(item.GetComponent<Collider>());
            return item;
        }

        static Material Lit(string name, Color color, float smoothness, float metallic, Color? emission = null)
        {
            string path = Materials + "/" + name + ".mat";
            if (materials.TryGetValue(name, out Material existing)) return existing;
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metallic);
            if (emission.HasValue)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", emission.Value);
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            return Save(material, path);
        }

        /// <summary>An unlit material that the bloom picks up; optionally additive and see-through.</summary>
        static Material Glow(string name, Color color, bool additive)
        {
            string path = Materials + "/" + name + ".mat";
            if (materials.TryGetValue(name, out Material existing)) return existing;
            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
            material.SetColor("_BaseColor", color);
            if (additive)
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 2f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.One);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
            }
            return Save(material, path);
        }

        static Material Save(Material material, string path)
        {
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(material, path);
            materials[material.name] = material;
            return material;
        }

        static PhysicsMaterial PhysicsAsset(string name, float dynamicFriction, float staticFriction)
        {
            string path = Materials + "/" + name + ".physicMaterial";
            AssetDatabase.DeleteAsset(path);
            var material = new PhysicsMaterial(name)
            {
                dynamicFriction = dynamicFriction,
                staticFriction = staticFriction,
                bounciness = 0f,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        /// <summary>A floor texture: a fine grid with a stronger line every fourth cell.</summary>
        static Texture2D GridTexture()
        {
            string path = Materials + "/FloorGrid.png";
            if (!File.Exists(path))
            {
                const int size = 512, cells = 4;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        int cell = size / cells;
                        bool major = x < 2 || y < 2;
                        bool minor = x % cell < 1 || y % cell < 1;
                        byte value = (byte)(major ? 34 : minor ? 22 : 12);
                        pixels[y * size + x] = new Color32(value, (byte)(value + 1), (byte)(value + 3), 255);
                    }
                }
                texture.SetPixels32(pixels);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
