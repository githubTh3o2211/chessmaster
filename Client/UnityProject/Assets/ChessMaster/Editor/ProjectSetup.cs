using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ChessMaster.Client;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace ChessMaster.EditorTools
{
    /// <summary>Erzeugt alle abgeleiteten Unity-Inhalte reproduzierbar aus Skripten und Rohdaten: Unity.exe -executeMethod ChessMaster.EditorTools.ProjectSetup.Run</summary>
    public static class ProjectSetup
    {
        private const string Root = "Assets/ChessMaster/", Art = Root + "Art/", Out = Root + "Settings/";
        public const string ScenePath = Root + "Main.unity";
        private static readonly string[] Kinds = { "pawn", "knight", "bishop", "rook", "queen", "king" };

        [MenuItem("ChessMaster/Projekt einrichten")]
        public static void Run()
        {
            Directory.CreateDirectory(Out + "Materials");
            Player();
            Imports();
            Pipelines();
            Assets();
            AssetDatabase.SaveAssets();
            Scene();
            AssetDatabase.SaveAssets();
            Debug.Log("ChessMaster: Projekt eingerichtet");
        }

        private static void Player()
        {
            PlayerSettings.companyName = "ChessMaster";
            PlayerSettings.productName = "ChessMaster";
            PlayerSettings.bundleVersion = "1.0.0";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.usePlayerLog = false; // Player.log laege sonst unter C:; --log-Datei siehe BUILD.md
            PlayerSettings.forceSingleInstance = false;
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed; // lokale Server und LAN laufen ohne TLS
            foreach (var t in new[] { NamedBuildTarget.Standalone, NamedBuildTarget.WebGL }) PlayerSettings.SetApiCompatibilityLevel(t, ApiCompatibilityLevel.NET_Standard);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x); // System.Diagnostics.Process fehlt in IL2CPP
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.WebGL, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Low);
            PlayerSettings.WebGL.template = "PROJECT:ChessMaster";
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip; // Brotli akzeptieren Browser nur ueber HTTPS
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.threadsSupport = false;
            var o = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
            o.FindProperty("activeInputHandler").intValue = 0;
            o.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------- Importe ----------

        private static void Imports()
        {
            foreach (string path in Files(Art, "*.jpg", "*.png"))
            {
                var t = (TextureImporter)AssetImporter.GetAtPath(path);
                string n = Path.GetFileNameWithoutExtension(path);
                bool detail = path.Contains("/Textures/") && !n.StartsWith("mark_") && n != "ground_fade" && n != "coordinates";
                t.textureType = n.EndsWith("_nor") ? TextureImporterType.NormalMap : TextureImporterType.Default;
                t.sRGBTexture = !n.EndsWith("_mask") && !n.EndsWith("_nor");
                t.alphaIsTransparency = !detail;
                t.wrapMode = detail ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                t.anisoLevel = 8;
                t.mipmapEnabled = true;
                t.maxTextureSize = path.Contains("app_icon") ? 1024 : detail ? 1024 : 512;
                t.npotScale = TextureImporterNPOTScale.None;
                t.textureCompression = path.Contains("/Icons/") || !detail ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
                if (detail) t.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "WebGL", overridden = true, maxTextureSize = 512, format = TextureImporterFormat.Automatic, textureCompression = TextureImporterCompression.Compressed });
                t.SaveAndReimport();
            }
            foreach (string path in Files(Art + "Hdri", "*.hdr"))
            {
                var t = (TextureImporter)AssetImporter.GetAtPath(path);
                var s = new TextureImporterSettings();
                t.ReadTextureSettings(s);
                s.textureShape = TextureImporterShape.TextureCube;
                s.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
                s.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
                s.seamlessCubemap = true;
                t.SetTextureSettings(s);
                t.maxTextureSize = 256;
                t.SaveAndReimport();
            }
            foreach (string path in Files(Art + "Pieces", "*.obj"))
            {
                var m = (ModelImporter)AssetImporter.GetAtPath(path);
                m.materialImportMode = ModelImporterMaterialImportMode.None;
                m.importAnimation = false; m.importCameras = false; m.importLights = false; m.animationType = ModelImporterAnimationType.None;
                m.useFileScale = false; m.globalScale = 1;
                m.importNormals = ModelImporterNormals.Import;
                m.importTangents = ModelImporterTangents.CalculateMikk;
                m.isReadable = false;
                m.meshCompression = ModelImporterMeshCompression.Off;
                m.SaveAndReimport();
            }
            foreach (string path in Files(Art + "Audio", "*.wav"))
            {
                var a = (AudioImporter)AssetImporter.GetAtPath(path);
                a.forceToMono = true;
                var s = a.defaultSampleSettings;
                s.loadType = AudioClipLoadType.DecompressOnLoad; s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = .8f; s.preloadAudioData = true;
                a.defaultSampleSettings = s;
                a.SaveAndReimport();
            }
        }

        private static IEnumerable<string> Files(string dir, params string[] patterns)
        {
            return patterns.SelectMany(p => Directory.GetFiles(dir, p, SearchOption.AllDirectories)).Select(p => p.Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal);
        }

        private static T Load<T>(string path) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) throw new FileNotFoundException("Asset fehlt: " + path + " (" + typeof(T).Name + ")");
            return a;
        }

        /// <summary>Legt ein Asset an oder ueberschreibt den Inhalt, sodass Verweise (GUID) erhalten bleiben.</summary>
        private static T Store<T>(T asset, string path) where T : UnityEngine.Object
        {
            var old = AssetDatabase.LoadAssetAtPath<T>(path);
            if (old == null) { AssetDatabase.CreateAsset(asset, path); return asset; }
            string name = old.name;
            EditorUtility.CopySerialized(asset, old);
            old.name = name;
            EditorUtility.SetDirty(old);
            return old;
        }

        // ---------- Rendering ----------

        private static void Pipelines()
        {
            var low = Pipeline("Low", 1f, 2, 1024, false, false, false);
            var medium = Pipeline("Medium", 1f, 4, 2048, true, true, true);
            var high = Pipeline("High", 1f, 4, 4096, true, true, false);
            GraphicsSettings.defaultRenderPipeline = high;

            var q = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = q.FindProperty("m_QualitySettings");
            var pipes = new[] { low, medium, high };
            var names = new[] { "Niedrig", "Mittel", "Hoch" };
            levels.arraySize = 3;
            for (int i = 0; i < 3; i++)
            {
                var l = levels.GetArrayElementAtIndex(i);
                l.FindPropertyRelative("name").stringValue = names[i];
                l.FindPropertyRelative("customRenderPipeline").objectReferenceValue = pipes[i];
                l.FindPropertyRelative("globalTextureMipmapLimit").intValue = i == 0 ? 1 : 0;
                l.FindPropertyRelative("anisotropicTextures").intValue = i == 0 ? 1 : 2;
                l.FindPropertyRelative("vSyncCount").intValue = 1;
                l.FindPropertyRelative("lodBias").floatValue = 2;
                l.FindPropertyRelative("excludedTargetPlatforms").arraySize = 0;
            }
            var perPlatform = q.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < perPlatform.arraySize; i++) perPlatform.GetArrayElementAtIndex(i).FindPropertyRelative("second").intValue = 2;
            q.FindProperty("m_CurrentQuality").intValue = 2;
            q.ApplyModifiedPropertiesWithoutUndo();
        }

        private static UniversalRenderPipelineAsset Pipeline(string name, float scale, int msaa, int shadowSize, bool softShadows, bool ao, bool cheapAo)
        {
            string rendererPath = Out + "Renderer" + name + ".asset", path = Out + "Pipeline" + name + ".asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, rendererPath);
                renderer.postProcessData = Load<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                if (ao)
                {
                    var type = typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion", true);
                    var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
                    feature.name = "Umgebungsverdeckung";
                    AssetDatabase.AddObjectToAsset(feature, renderer);
                    string guid; long id;
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out guid, out id);
                    var r = new SerializedObject(renderer);
                    r.FindProperty("m_RendererFeatures").arraySize = 1;
                    r.FindProperty("m_RendererFeatures").GetArrayElementAtIndex(0).objectReferenceValue = feature;
                    r.FindProperty("m_RendererFeatureMap").arraySize = 1;
                    r.FindProperty("m_RendererFeatureMap").GetArrayElementAtIndex(0).longValue = id;
                    r.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.SaveAssets();
            }
            foreach (var feature in renderer.rendererFeatures)
            {
                var f = new SerializedObject(feature);
                f.FindProperty("m_Settings.Intensity").floatValue = 1.6f;
                f.FindProperty("m_Settings.DirectLightingStrength").floatValue = .35f;
                f.FindProperty("m_Settings.Radius").floatValue = .22f;
                f.FindProperty("m_Settings.Falloff").floatValue = 60;
                f.FindProperty("m_Settings.Downsample").boolValue = cheapAo;
                f.FindProperty("m_Settings.Samples").intValue = cheapAo ? 1 : 0;
                f.ApplyModifiedPropertiesWithoutUndo();
            }
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null) { asset = UniversalRenderPipelineAsset.Create(renderer); AssetDatabase.CreateAsset(asset, path); }
            var p = new SerializedObject(asset);
            Action<string, int> set = (field, v) => { var x = p.FindProperty(field); if (x == null) throw new MissingFieldException(field); if (x.propertyType == SerializedPropertyType.Boolean) x.boolValue = v != 0; else x.intValue = v; };
            set("m_MSAA", msaa); set("m_SupportsHDR", 1);
            set("m_MainLightShadowmapResolution", shadowSize); set("m_MainLightShadowsSupported", 1);
            set("m_AdditionalLightsRenderingMode", 1); set("m_AdditionalLightsPerObjectLimit", 2); set("m_AdditionalLightShadowsSupported", 0);
            set("m_SoftShadowsSupported", softShadows ? 1 : 0); set("m_SoftShadowQuality", cheapAo ? 2 : 3);
            set("m_ShadowCascadeCount", 1);
            p.FindProperty("m_ShadowDistance").floatValue = 60;
            p.FindProperty("m_RenderScale").floatValue = scale;
            p.FindProperty("m_ShadowDepthBias").floatValue = .6f; p.FindProperty("m_ShadowNormalBias").floatValue = .4f;
            p.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        // ---------- Materialien und Themen ----------

        private static Material Lit(string name, string texture, Color tint, float smoothness, float metallic = 0, float bump = .5f, float tile = 1, bool wood = true)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            if (texture != null)
            {
                string t = Art + "Textures/" + texture;
                m.SetTexture("_BaseMap", Load<Texture2D>(t + "_diff.jpg"));
                m.SetTexture("_BumpMap", Load<Texture2D>(t + "_nor.jpg"));
                m.SetFloat("_BumpScale", bump);
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_MetallicGlossMap", Load<Texture2D>(t + "_mask.png"));
                m.EnableKeyword("_METALLICSPECGLOSSMAP");
                m.SetTextureScale("_BaseMap", Vector2.one * tile);
            }
            return Store(m, Out + "Materials/" + name + ".mat");
        }

        private static Material Clear(string name, string shader, string texture, Color tint, int queue)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/" + shader));
            m.SetFloat("_Surface", 1);
            m.SetFloat("_Blend", 0);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0);
            m.SetFloat("_BlendModePreserveSpecular", 0);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetShaderPassEnabled("DepthOnly", false);
            m.renderQueue = queue;
            m.SetColor("_BaseColor", tint);
            if (texture != null) m.SetTexture("_BaseMap", Load<Texture2D>(Art + "Textures/" + texture + ".png"));
            if (shader == "Lit") m.SetFloat("_Smoothness", .25f);
            return Store(m, Out + "Materials/" + name + ".mat");
        }

        private static Color C(string hex) { Color c; if (!ColorUtility.TryParseHtmlString(hex, out c)) throw new ArgumentException(hex); return c; }

        private static void Assets()
        {
            var a = ScriptableObject.CreateInstance<GameAssets>();
            const int marks = 3010;
            a.Dot = Clear("MarkDot", "Unlit", "mark_dot", Color.white, marks);
            a.Ring = Clear("MarkRing", "Unlit", "mark_ring", Color.white, marks);
            a.SquareMark = Clear("MarkSquare", "Unlit", "mark_square", Color.white, marks - 4);
            a.FrameMark = Clear("MarkFrame", "Unlit", "mark_frame", Color.white, marks - 2);
            a.Glow = Clear("MarkGlow", "Unlit", "mark_glow", Color.white, marks - 1);
            a.Arrow = Clear("Arrow", "Unlit", null, new Color(.35f, .72f, .95f, .85f), marks + 4);
            a.Icon2D = Clear("Icon2D", "Unlit", null, Color.white, marks + 2);

            a.Themes = new[]
            {
                new GameAssets.Theme
                {
                    Id = "classic", DisplayName = "Klassisch", DefaultPieceSet = "Staunton",
                    Light = Lit("ClassicLight", "white_maple_veneer", C("#EBD9BC"), .95f, 0, .35f),
                    Dark = Lit("ClassicDark", "american_walnut_veneer", C("#D59A6A"), .95f, 0, .35f),
                    Frame = Lit("ClassicFrame", "black_walnut_veneer_01", C("#7E5A46"), 1f, 0, .5f),
                    Inlay = Lit("ClassicInlay", null, C("#C99A4B"), .72f, .9f),
                    Ground = Clear("ClassicGround", "Lit", "ground_fade", C("#1B3A30"), 2900),
                    WhitePiece = Lit("ClassicWhitePiece", "white_maple_veneer", C("#FFF1DC"), 1.6f, 0, .15f, .5f),
                    BlackPiece = Lit("ClassicBlackPiece", "rosewood_veneer1", C("#6E4A40"), .62f, 0, .15f, .5f),
                    Coordinates = Clear("ClassicCoordinates", "Unlit", "coordinates", C("#E2C48E"), 2990),
                    Background = C("#10211C"), KeyLight = C("#FFE9CC"), KeyIntensity = 2.1f, Reflection = .75f,
                    Sky = C("#7E8C94"), Equator = C("#5E564C"), GroundAmbient = C("#2A2420"), LastMove = new Color(.95f, .72f, .20f, .55f), Select = new Color(.30f, .72f, .42f, .90f)
                },
                new GameAssets.Theme
                {
                    Id = "modern", DisplayName = "Modern", DefaultPieceSet = "Modern",
                    Light = Lit("ModernLight", null, C("#647080"), .50f, .05f),
                    Dark = Lit("ModernDark", null, C("#1A2029"), .52f, .10f),
                    Frame = Lit("ModernFrame", null, C("#0F1319"), .60f, .30f),
                    Inlay = Lit("ModernInlay", null, C("#4FC3D9"), .8f, .6f),
                    Ground = Clear("ModernGround", "Lit", "ground_fade", C("#12161C"), 2900),
                    WhitePiece = Lit("ModernWhitePiece", null, C("#E9EDF1"), .68f, 0),
                    BlackPiece = Lit("ModernBlackPiece", null, C("#3A4250"), .74f, .75f),
                    Coordinates = Clear("ModernCoordinates", "Unlit", "coordinates", C("#8FA3B5"), 2990),
                    Background = C("#0E1116"), KeyLight = C("#E6F0FF"), KeyIntensity = 1.9f, Reflection = .8f,
                    Sky = C("#76869A"), Equator = C("#4A5260"), GroundAmbient = C("#20242C"), LastMove = new Color(.25f, .72f, .85f, .50f), Select = new Color(.35f, .88f, .95f, .90f)
                },
                new GameAssets.Theme
                {
                    Id = "minimal", DisplayName = "Minimalistisch", DefaultPieceSet = "Modern",
                    Light = Lit("MinimalLight", null, C("#F2F1EC"), .25f),
                    Dark = Lit("MinimalDark", null, C("#A9BDB4"), .25f),
                    Frame = Lit("MinimalFrame", null, C("#DAD9D2"), .3f),
                    Inlay = Lit("MinimalInlay", null, C("#B9BFB9"), .3f),
                    Ground = Clear("MinimalGround", "Lit", "ground_fade", C("#DDE3DF"), 2900),
                    WhitePiece = Lit("MinimalWhitePiece", null, C("#FFFFFF"), .35f),
                    BlackPiece = Lit("MinimalBlackPiece", null, C("#3D4A48"), .4f),
                    Coordinates = Clear("MinimalCoordinates", "Unlit", "coordinates", C("#6F7C76"), 2990),
                    Background = C("#CBD5D0"), KeyLight = C("#FFFDF8"), KeyIntensity = 1.5f, Reflection = .7f,
                    Sky = C("#B9C3C6"), Equator = C("#9FA5A2"), GroundAmbient = C("#7E837F"), LastMove = new Color(.96f, .74f, .28f, .60f), Select = new Color(.16f, .55f, .44f, .90f)
                }
            };
            a.PieceSets = new[] { "Staunton", "Modern" }.Select(id => new GameAssets.PieceSet { Id = id, Meshes = Kinds.Select(k => MeshOf(Art + "Pieces/" + id + "/" + k + ".obj")).ToArray() }).ToArray();
            a.WhiteIcons = Kinds.Select(k => Load<Texture2D>(Art + "Icons/w_" + k + ".png")).ToArray();
            a.BlackIcons = Kinds.Select(k => Load<Texture2D>(Art + "Icons/b_" + k + ".png")).ToArray();
            a.Sounds = Files(Art + "Audio", "*.wav").Select(Load<AudioClip>).ToArray();
            a.Reflection = Load<Cubemap>(Art + "Hdri/photo_studio_01.hdr");
            a.Volume = Volume();
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { Load<Texture2D>(Art + "Icons/app_icon.png") }, IconKind.Any);
            Store(a, Out + "GameAssets.asset");
        }

        private static Mesh MeshOf(string path) { var m = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().FirstOrDefault(); if (m == null) throw new FileNotFoundException(path); return m; }

        private static VolumeProfile Volume()
        {
            string path = Out + "PostProcessing.asset";
            AssetDatabase.DeleteAsset(path);
            var v = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(v, path);
            var tone = v.Add<Tonemapping>(); tone.mode.Override(TonemappingMode.Neutral);
            var bloom = v.Add<Bloom>(); bloom.threshold.Override(1.1f); bloom.intensity.Override(.18f); bloom.scatter.Override(.6f);
            var color = v.Add<ColorAdjustments>(); color.postExposure.Override(.12f); color.contrast.Override(8); color.saturation.Override(4);
            foreach (var c in v.components) AssetDatabase.AddObjectToAsset(c, v);
            EditorUtility.SetDirty(v);
            return v;
        }

        // ---------- Szene ----------

        private static void Scene()
        {
            string panelPath = Out + "Panel.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null) { panel = ScriptableObject.CreateInstance<PanelSettings>(); AssetDatabase.CreateAsset(panel, panelPath); }
            panel.themeStyleSheet = Load<ThemeStyleSheet>(Root + "UI/Theme.tss");
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = 1;
            EditorUtility.SetDirty(panel);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Erst jetzt laden: NewScene entlaedt nicht referenzierte Assets und macht aeltere Verweise ungueltig.
            var assets = Load<GameAssets>(Out + "GameAssets.asset");
            panel = Load<PanelSettings>(panelPath);
            var cam = new GameObject("Kamera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.gameObject.AddComponent<AudioListener>();
            var data = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.dithering = true;

            var key = new GameObject("Hauptlicht").AddComponent<Light>();
            key.type = LightType.Directional;
            key.shadows = LightShadows.Soft;
            key.shadowStrength = .82f;
            key.transform.rotation = Quaternion.Euler(52, -38, 0);
            key.gameObject.AddComponent<UniversalAdditionalLightData>();
            var fill = new GameObject("Aufhelllicht").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.shadows = LightShadows.None;
            fill.intensity = .35f;
            fill.color = C("#BFD4FF");
            fill.transform.rotation = Quaternion.Euler(35, 140, 0);
            fill.gameObject.AddComponent<UniversalAdditionalLightData>();
            fill.transform.SetParent(key.transform, true); // dreht sich mit dem Hauptlicht zur Spielerseite
            RenderSettings.sun = key;
            RenderSettings.fog = false;
            RenderSettings.skybox = null;

            var volume = new GameObject("Bildbearbeitung").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = assets.Volume;

            var ui = new GameObject("Oberflaeche").AddComponent<UIDocument>();
            ui.panelSettings = panel;
            var go = new GameObject("App");
            var audio = go.AddComponent<AudioSource>();
            audio.playOnAwake = false; audio.spatialBlend = 0;
            var app = new SerializedObject(go.AddComponent<App>());
            app.FindProperty("_assets").objectReferenceValue = assets;
            app.FindProperty("_camera").objectReferenceValue = cam;
            app.FindProperty("_keyLight").objectReferenceValue = key;
            app.FindProperty("_document").objectReferenceValue = ui;
            app.FindProperty("_audio").objectReferenceValue = audio;
            app.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
