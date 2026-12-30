#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

// Menu: SpotKick > Build Game Scene
// Creates Assets/Scenes/SpotKick.unity with the pitch, goal, ball, player, keeper and UI as real
// objects you can see and edit in the Hierarchy, and saves materials, prefabs and other files in Assets.
public static class SpotKickSceneBuilder
{
    const string ScenePath = "Assets/Scenes/SpotKick.unity";
    const string TemplateScene = "Assets/Scenes/SampleScene.unity";

    [MenuItem("SpotKick/Build Game Scene")]
    public static void BuildScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("SpotKick", "Stop Play mode first, then run this again.", "OK");
            return;
        }
        if (!File.Exists(TemplateScene))
        {
            EditorUtility.DisplayDialog("SpotKick", "Could not find " + TemplateScene + ".", "OK");
            return;
        }
        if (File.Exists(ScenePath) && !EditorUtility.DisplayDialog("SpotKick",
                "Assets/Scenes/SpotKick.unity already exists.\nRebuild it from scratch? (your changes to it will be lost)", "Rebuild", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        foreach (string folder in new[] { "Materials", "Prefabs", "Meshes", "Textures", "PhysicsMaterials", "Animators" })
            EnsureFolder("Assets", folder);

        // start from the template scene so the camera, light and post-processing volume come along
        if (File.Exists(ScenePath)) AssetDatabase.DeleteAsset(ScenePath);
        if (!AssetDatabase.CopyAsset(TemplateScene, ScenePath))
        {
            EditorUtility.DisplayDialog("SpotKick", "Could not create " + ScenePath + ".", "OK");
            return;
        }
        AssetDatabase.Refresh();
        EditorSceneManager.OpenScene(ScenePath);

        PenaltyGame.MaterialHook = GetOrCreateMaterial;
        PenaltyGame.PhysicsHook = SavePhysicsMaterial;
        Stadium.SaveAsset = SaveGenerated;
        Stadium.GrassTexture = LoadTurfTexture("Grass.png", false);
        Stadium.StripeTexture = LoadTurfTexture("Stripes.png", true);
        Stadium.GrassNormal = null;
        Stadium.GrassTileMeters = 5f;
        Stadium.GrassTint = Color.white;
        // the downloaded "Seamless Grass Pattern Textures" pack: its mowing stripes are already in the picture
        Texture2D packGrass = LoadPackTexture(GrassPack + "Grass Pattern II (Diffuse).png", false);
        if (packGrass != null)
        {
            Stadium.GrassTexture = packGrass;
            Stadium.GrassNormal = LoadPackTexture(GrassPack + "Grass Pattern II (Normal).png", true);
            Stadium.GrassTileMeters = 55f;                       // 5 light + 5 dark stripes, each about 5.5 m wide
            Stadium.GrassTint = new Color(0.86f, 0.86f, 1f);     // takes a little of the yellow out
            Stadium.StripeTexture = null;                        // no second set of stripes on top
        }
        Stadium.VariationTexture = LoadTurfTexture("Turf_Variation.png", true);
        Stadium.WearTexture = LoadTurfTexture("Goalmouth_Wear.png", true);
        Stadium.TurfMaterial = Stadium.GrassTexture != null ? null : MakeTurf();
        Stadium.CloudTextures = LoadClouds();
        Stadium.SkyPool = LoadSkies();
        ImportSprites();
        try
        {
            // the 3D stadium goes in first: the crowd and the fans are placed on its terraces by raycasting
            PlaceModelStadium();

            // characters first (the game code finds objects called "Player" and "Keeper" and uses them)
            CreateCharacters();

            GameObject manager = new GameObject("GameManager");
            PenaltyGame game = manager.AddComponent<PenaltyGame>();
            if (calibratedContact > 0f) game.kickContactTime = calibratedContact;
            // fonts from the 20 Logo Templates pack (falls back to Poppins if the pack is missing)
            const string lp = "Assets/20 Logos PSD/Fonts/";
            game.titleFont = LoadFontPath(lp + "peacesans/Peace Sans Webfont.ttf", "Poppins-BoldItalic");
            game.boldFont = LoadFontPath(lp + "firasansheavy/FiraSans-ExtraBold.otf", "Poppins-Bold");
            game.bodyFont = LoadFontPath(lp + "firasansheavy/FiraSans-Medium.otf", "Poppins-Medium");
            Hud.AccentFont = LoadFontPath(lp + "kaushanscript/KaushanScript-Regular.otf", "Poppins-BoldItalic");
            game.hasWalk = hasWalkClip;
            game.kits7 = new[] { AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Player_Body.mat"),
                                 MakeKit("Kit_Purple_7"), MakeKit("Kit_Green_7") };
            game.kits10 = new[] { AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Rival_Body.mat"),
                                  MakeKit("Kit_Purple_10"), MakeKit("Kit_Green_10") };
            game.celebrateStates = celebrateNames;
            game.disappointStates = disappointNames;
            game.skinNames = pendingSkinNames ?? new string[0];
            game.EditorBuildWorld();
            AssignSounds(game);
            ApplyBallMaterial(game);

            SaveNetMesh();
            SaveReticleSprite();
            SavePrefab("Ball");
            SavePrefab("Player");
            SavePrefab("Rival");
            SavePrefab("Keeper");
            SavePrefab("Goal");
            SavePrefab("Pitch");
            SavePrefab("UI");
            RemoveTempColliders();
            OrganiseHierarchy();
        }
        finally
        {
            PenaltyGame.MaterialHook = null;
            PenaltyGame.PhysicsHook = null;
            Stadium.SaveAsset = null;
            Stadium.TurfMaterial = null;
            Stadium.CloudTextures = null;
            Stadium.SkyPool = null;
            Stadium.GrassTexture = null;
            Stadium.StripeTexture = null;
            Stadium.VariationTexture = null;
            Stadium.WearTexture = null;
            Hud.CircleSprite = null;
            Hud.PanelSprite = null;
            Hud.TrophySprite = null;
            Hud.AccentFont = null;
            Hud.LogoSprite = null;
            Hud.ButtonSprite = null;
            Stadium.UseModel = false;
            RemoveTempColliders();
        }

        EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(), ScenePath);

        // the game's name in the window title / build
        PlayerSettings.productName = "TopBins";

        // make sure the scene is in File > Build Profiles
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Object>(ScenePath));
        EditorUtility.DisplayDialog("SpotKick",
            "Done!\n\nScene: Assets/Scenes/SpotKick.unity\nPrefabs: Assets/Prefabs\nMaterials: Assets/Materials\n\nPress Play to try it.", "OK");
    }

    // ------------------------------------------------------------------
    // CHARACTERS (Mixamo models + animation controllers)
    // ------------------------------------------------------------------
    const string PlayerFbx = "Assets/CharactersPlayer/Player.fbx";
    const string KeeperFbx = "Assets/CharactersKeeper/Keeper.fbx";

    static void CreateCharacters()
    {
        pendingSkinNames = new string[0];
        skinMatsMade.Clear();
        GameObject playerModel = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerFbx);
        if (playerModel != null)
        {
            // every extra reaction clip you add (Player_Celebrate2.fbx, Player_Victory.fbx, Player_Defeated.fbx ...) is picked up
            List<string> stateNames = new List<string> { "Idle", "Kick" };
            List<string> clipPaths = new List<string> { "Assets/AnimationsPlayer/Player_Idle.fbx", "Assets/AnimationsPlayer/Player_Kick.fbx" };
            List<string> back = new List<string> { "Kick" };
            celebrateNames = FindReactions(stateNames, clipPaths, back, "Celebrate",
                new[] { "Player_Celebrate", "Player_Victory", "Player_Dance", "Player_Happy", "Player_Joy" });
            disappointNames = FindReactions(stateNames, clipPaths, back, "Disappointed",
                new[] { "Player_Disappointed", "Player_Defeat", "Player_Sad", "Player_Frustrat", "Player_Dismiss" });
            // the same two characters also keep goal, so their controller carries the goalkeeper clips too
            bool haveKeeperClips = File.Exists("Assets/AnimationsKeeper/Keeper_Idle.fbx") && File.Exists("Assets/AnimationsKeeper/Keeper_DiveLeft.fbx")
                                   && File.Exists("Assets/AnimationsKeeper/Keeper_DiveRight.fbx") && File.Exists("Assets/AnimationsKeeper/Keeper_Jump.fbx");
            string walkPath = FindFileNoCase("Assets/AnimationsPlayer", "Player_Walk.fbx");
            hasWalkClip = walkPath != null;
            if (hasWalkClip)
            {
                stateNames.Add("Walk");
                clipPaths.Add(walkPath);
            }
            if (haveKeeperClips)
            {
                stateNames.AddRange(new[] { "KeeperIdle", "DiveLeft", "DiveRight", "Jump" });
                clipPaths.AddRange(new[] { "Assets/AnimationsKeeper/Keeper_Idle.fbx", "Assets/AnimationsKeeper/Keeper_DiveLeft.fbx",
                                           "Assets/AnimationsKeeper/Keeper_DiveRight.fbx", "Assets/AnimationsKeeper/Keeper_Jump.fbx" });
                back.AddRange(new[] { "DiveLeft", "DiveRight", "Jump" });
                // optional extra goalkeeper saves (Mixamo): Assets/AnimationsKeeper/Keeper_Catch.fbx etc.
                foreach (string extra in new[] { "Catch", "BodyBlock", "Scoop", "SaveLeft", "SaveRight" })
                {
                    string ep = FindFileNoCase("Assets/AnimationsKeeper", "Keeper_" + extra + ".fbx");
                    if (ep == null) continue;
                    stateNames.Add("Keeper" + extra);
                    clipPaths.Add(ep);
                    back.Add("Keeper" + extra);
                }
            }
            AnimatorController controller = BuildController("Assets/Animators/CharacterController.controller",
                stateNames.ToArray(), clipPaths.ToArray(), back.ToArray());
            GameObject root = new GameObject("Player");
            root.transform.position = PenaltyGame.PlayerStartAnimated;
            root.transform.rotation = Quaternion.identity;
            GameObject pm = AddModel(root.transform, playerModel, PlayerFbx, controller);
            ApplyCharacterMaterials(pm, true);
            CalibrateKick(root, pm);
            if (haveKeeperClips) AddKeeperColliders(pm.transform);

            // the computer's kicker: same model and animations, #10 shirt in light blue, white shorts and socks
            GameObject rroot = new GameObject("Rival");
            rroot.transform.position = root.transform.position + new Vector3(3f, 0f, 0f);   // stands aside in the scene; the game moves him onto the spot
            rroot.transform.rotation = Quaternion.identity;
            GameObject rm = AddModel(rroot.transform, playerModel, PlayerFbx, controller);
            ApplyRivalMaterials(rm);
            if (haveKeeperClips) AddKeeperColliders(rm.transform);

            // extra player skins: every other FBX in Assets/CharactersPlayer (Player_2, Player_Racer, Player_Girl, ...)
            // goes into both characters, switched off; the game turns on the one you pick
            List<string> skinNames = new List<string>();
            foreach (string f in Directory.GetFiles("Assets/CharactersPlayer", "*.fbx"))
            {
                string path = f.Replace('\\', '/');
                if (Path.GetFileName(path).ToLower() == "player.fbx") continue;
                GameObject skinAsset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (skinAsset == null) continue;
                string sn = Path.GetFileNameWithoutExtension(path);
                foreach (GameObject r0 in new[] { root, rroot })
                {
                    GameObject sm = AddModel(r0.transform, skinAsset, path, controller);
                    sm.name = "Skin_" + sn;
                    MakeSkinMaterials(sm, path, sn);
                    if (haveKeeperClips) AddKeeperColliders(sm.transform);
                    sm.SetActive(false);
                }
                skinNames.Add(sn);
            }
            pendingSkinNames = skinNames.ToArray();

            CreateFans(playerModel, controller);
            // when both characters can keep goal, the separate yellow keeper is not needed
            if (haveKeeperClips) return;
        }
        else Debug.LogWarning("SpotKick: " + PlayerFbx + " not found - using the simple player figure.");

        GameObject keeperModel = AssetDatabase.LoadAssetAtPath<GameObject>(KeeperFbx);
        if (keeperModel != null)
        {
            AnimatorController controller = BuildController("Assets/Animators/KeeperController.controller",
                new[] { "Idle", "DiveLeft", "DiveRight", "Jump" },
                new[] { "Assets/AnimationsKeeper/Keeper_Idle.fbx", "Assets/AnimationsKeeper/Keeper_DiveLeft.fbx",
                        "Assets/AnimationsKeeper/Keeper_DiveRight.fbx", "Assets/AnimationsKeeper/Keeper_Jump.fbx" },
                new[] { "DiveLeft", "DiveRight", "Jump" });
            GameObject root = new GameObject("Keeper");
            root.transform.position = new Vector3(0f, 0f, PenaltyGame.KeeperZ);
            root.transform.rotation = Quaternion.Euler(0f, 180f, 0f);   // faces the player
            GameObject model = AddModel(root.transform, keeperModel, KeeperFbx, controller);
            ApplyCharacterMaterials(model, false);
            AddKeeperColliders(model.transform);
        }
        else Debug.LogWarning("SpotKick: " + KeeperFbx + " not found - using the simple keeper figure.");
    }

    static string[] pendingSkinNames;
    static readonly HashSet<string> skinMatsMade = new HashSet<string>();   // made during this build (shared by both characters)

    // URP materials for a downloaded Mixamo character: pull its pictures out of the FBX, then one Lit material per part
    static void MakeSkinMaterials(GameObject model, string fbxPath, string skinName)
    {
        string texDir = "Assets/CharactersPlayer/Textures/" + skinName;
        if (!Directory.Exists(texDir))
        {
            Directory.CreateDirectory(texDir);
            ModelImporter mi = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (mi != null && mi.ExtractTextures(texDir)) { AssetDatabase.Refresh(); mi.SaveAndReimport(); }
        }
        string[] texFiles = Directory.Exists(texDir) ? Directory.GetFiles(texDir) : new string[0];
        Dictionary<Material, Material> made = new Dictionary<Material, Material>();
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Material src = mats[i];
                if (src == null) continue;
                Material done;
                if (made.TryGetValue(src, out done)) { mats[i] = done; continue; }
                string reusePath = "Assets/Materials/" + ("Skin_" + skinName + "_" + src.name).Replace(":", "_").Replace("/", "_") + ".mat";
                if (skinMatsMade.Contains(reusePath))
                {
                    Material again = AssetDatabase.LoadAssetAtPath<Material>(reusePath);
                    if (again != null) { made[src] = again; mats[i] = again; continue; }
                }
                Texture tex = null, nrm = null;
                if (src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
                if (tex == null && src.HasProperty("_MainTex")) tex = src.GetTexture("_MainTex");
                if (src.HasProperty("_BumpMap")) nrm = src.GetTexture("_BumpMap");
                string key = src.name.ToLower().Replace("mat", "").Replace("_", "").Trim();
                if (tex == null)
                    foreach (string tf in texFiles)
                    {
                        string tn = Path.GetFileNameWithoutExtension(tf).ToLower();
                        if (tf.EndsWith(".meta") || !tn.Replace("_", "").Contains(key) || tn.Contains("normal")) continue;
                        tex = AssetDatabase.LoadAssetAtPath<Texture>(tf.Replace('\\', '/'));
                        if (tex != null) break;
                    }
                Material m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                m.name = "Skin_" + skinName + "_" + src.name;
                Color col = src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : (src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
                col.a = 1f;
                m.SetColor("_BaseColor", tex != null ? Color.white : col);
                if (tex != null) m.SetTexture("_BaseMap", tex);
                if (nrm != null) { m.SetTexture("_BumpMap", nrm); m.EnableKeyword("_NORMALMAP"); }
                m.SetFloat("_Smoothness", 0.3f);
                string ln = src.name.ToLower();
                if (ln.Contains("hair") || ln.Contains("lash") || ln.Contains("brow"))
                {
                    m.SetFloat("_AlphaClip", 1f);
                    m.SetFloat("_Cutoff", 0.4f);
                    m.EnableKeyword("_ALPHATEST_ON");
                    m.SetFloat("_Cull", 0f);
                }
                string matPath = "Assets/Materials/" + m.name.Replace(":", "_").Replace("/", "_") + ".mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(matPath) != null) AssetDatabase.DeleteAsset(matPath);
                AssetDatabase.CreateAsset(m, matPath);
                skinMatsMade.Add(matPath);
                made[src] = m;
                mats[i] = m;
            }
            r.sharedMaterials = mats;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
        }
    }

    static bool hasWalkClip;

    // ------------------------------------------------------------------
    // FANS: a front row of real 3D supporters behind the goal
    // ------------------------------------------------------------------
    static void CreateFans(GameObject playerModel, RuntimeAnimatorController controller)
    {
        // your Mixamo fan (Assets/CharactersFan/Fan.fbx) with its own idle / cheer / clap / sad animations;
        // falls back to copies of the player if the fan is missing
        const string fanFbx = "Assets/CharactersFan/Fan.fbx";
        GameObject fanModel = AssetDatabase.LoadAssetAtPath<GameObject>(fanFbx);
        bool custom = fanModel != null;
        if (!custom) fanModel = playerModel;
        string fbxPath = custom ? fanFbx : PlayerFbx;
        int count = custom ? 64 : 22;   // two rows of real 3D fans

        RuntimeAnimatorController fanController = controller;
        string[] cheer = celebrateNames, sad = disappointNames;
        string idle = "Idle";
        if (custom)
        {
            string[] names = { "Idle", "Cheer", "Clap", "Sad" };
            List<string> states = new List<string>(), clips = new List<string>();
            foreach (string n in names)
            {
                string f = FindFileNoCase("Assets/AnimationsFan", "Fan_" + n + ".fbx");
                if (f != null) { states.Add(n); clips.Add(f); }
            }
            if (states.Count > 0 && states[0] == "Idle")
            {
                fanController = BuildController("Assets/Animators/FanController.controller", states.ToArray(), clips.ToArray(), new[] { "Cheer", "Clap", "Sad" });
                List<string> c = new List<string>();
                if (states.Contains("Cheer")) c.Add("Cheer");
                if (states.Contains("Clap")) c.Add("Clap");
                cheer = c.Count > 0 ? c.ToArray() : new[] { "Idle" };
                sad = states.Contains("Sad") ? new[] { "Sad" } : new[] { "Idle" };
            }
        }

        // materials: one shared body, shirts in the two teams' colours (the shirt is its own mesh on the Mixamo fan)
        Material red = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Player_Body.mat");
        Material blue = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Rival_Body.mat");
        Material hair = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Player_Hair.mat");
        Material fanBody = null, fanLashes = null;
        Material[] shirts = null;
        if (custom && File.Exists(TexDir + "Fan_Diffuse.png"))
        {
            fanBody = MakeCharMaterial("Fan_Body", "Fan_Diffuse.png", null, Color.white, false);
            fanLashes = MakeCharMaterial("Fan_Lashes", "Fan_Diffuse.png", null, Color.white, true);
            shirts = new[]
            {
                MakeCharMaterial("Fan_Shirt_Red", "Fan_Diffuse.png", null, new Color(0.92f, 0.16f, 0.16f), false),
                MakeCharMaterial("Fan_Shirt_Sky", "Fan_Diffuse.png", null, new Color(0.45f, 0.72f, 1f), false),
                MakeCharMaterial("Fan_Shirt_White", "Fan_Diffuse.png", null, Color.white, false),
                MakeCharMaterial("Fan_Shirt_Gold", "Fan_Diffuse.png", null, new Color(1f, 0.78f, 0.25f), false),
            };
        }

        GameObject root = new GameObject("Fans");
        Fans fans = root.AddComponent<Fans>();
        List<Animator> list = new List<Animator>();
        System.Random rng = new System.Random(21);
        Physics.SyncTransforms();
        for (int i = 0; i < count; i++)
        {
            float u = count == 1 ? 0.5f : i / (float)(count - 1);
            float x = Mathf.Lerp(-18f, 18f, u) + (float)(rng.NextDouble() - 0.5) * 0.5f;
            float z = 17.7f + (float)rng.NextDouble() * 0.6f;
            float y = 0f;
            if (Stadium.UseModel)
            {
                // a pitch-side fan zone: in front of the stand wall, just behind the ad boards, so they are always in view
                // two staggered rows; the back row stands on a step so you can see them over the front row
                int row = i % 2;
                float ur = (i / 2) / Mathf.Max(1f, count / 2 - 1f);
                x = Mathf.Lerp(-21f, 21f, ur) + row * 0.33f + (float)(rng.NextDouble() - 0.5) * 0.3f;
                z = 18.4f + row * 1.25f + (float)rng.NextDouble() * 0.35f;
                y = row * 0.32f;
            }
            GameObject f = new GameObject("Fan" + i);
            f.transform.SetParent(root.transform, false);
            f.transform.position = new Vector3(x, y, z);
            f.transform.rotation = Quaternion.Euler(0f, 180f + (float)(rng.NextDouble() - 0.5) * 30f, 0f);
            float sc = 0.92f + (float)rng.NextDouble() * 0.14f;
            f.transform.localScale = new Vector3(sc, sc, sc);
            GameObject m = AddModel(f.transform, fanModel, fbxPath, fanController);
            foreach (Renderer r in m.GetComponentsInChildren<Renderer>())
            {
                Material[] mats = r.sharedMaterials;
                string rn = r.gameObject.name.ToLower();
                for (int k = 0; k < mats.Length; k++)
                {
                    string n = mats[k] != null ? mats[k].name.ToLower() : "";
                    if (custom && fanBody != null)
                    {
                        if (rn.Contains("shirt")) mats[k] = shirts[(i + rng.Next(2)) % 2 == 0 ? (rng.NextDouble() < 0.8 ? 0 : 3) : (rng.NextDouble() < 0.8 ? 1 : 2)];
                        else if (rn.Contains("eyelash") || n.Contains("hair")) mats[k] = fanLashes;
                        else mats[k] = fanBody;
                    }
                    else if (!custom)
                        mats[k] = n.Contains("hair") && hair != null ? hair : ((i % 2 == 0) ? red : blue);
                }
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Animator a = m.GetComponent<Animator>();
            if (a != null) list.Add(a);
        }
        fans.fans = list.ToArray();
        fans.idleState = idle;
        fans.cheerStates = cheer;
        fans.sadStates = sad;
    }

    static string FindFileNoCase(string folder, string fileName)
    {
        if (!Directory.Exists(folder)) return null;
        foreach (string f in Directory.GetFiles(folder))
            if (string.Equals(Path.GetFileName(f), fileName, System.StringComparison.OrdinalIgnoreCase))
                return f.Replace('\\', '/');
        return null;
    }

    // ------------------------------------------------------------------
    // 3D STADIUM MODEL ("low-poly football stadium" by Midox, CC-BY) in Assets/Stadium
    // ------------------------------------------------------------------
    static readonly List<MeshCollider> tempColliders = new List<MeshCollider>();

    static Bounds WorldBounds(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>();
        Bounds b = rs.Length > 0 ? rs[0].bounds : new Bounds(go.transform.position, Vector3.zero);
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static void PlaceModelStadium()
    {
        string path = FindFileNoCase("Assets/Stadium/source", "Stadium.fbx");
        GameObject prefab = path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
        Stadium.UseModel = prefab != null;
        if (prefab == null) return;

        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.name = "StadiumModel";
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        go.transform.localScale = Vector3.one;
        Bounds b = WorldBounds(go);
        if (b.size.x > b.size.z)   // make the long side run along z, like our pitch
        {
            go.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            b = WorldBounds(go);
        }
        // the model is 650 units long when its pitch is 328: scale so the pitch is a real 105 m
        float k = 208.2f / Mathf.Max(0.001f, b.size.z);
        go.transform.localScale = Vector3.one * k;
        b = WorldBounds(go);
        // its pitch surface is 4.5 of its 180 height units above the lowest point; sink it just under our turf
        float pitchTop = b.min.y + b.size.y * (4.5f / 180.2f);
        // and 2.6 m deeper still: the stand walls were too tall from a pitch-level camera (the extra sits under our turf)
        go.transform.position += new Vector3(-b.center.x, -pitchTop - 2.6f, -41.5f - b.center.z);

        // our own materials instead of the flat grey (matched by the model's material names)
        Material invisible = StadiumMaterial("Stadium_Hidden", new Color(0f, 0f, 0f, 0f), 0f, 0f, Color.black, true);
        Material seats = StadiumMaterial("Stadium_Seats", new Color(0.2f, 0.16f, 0.36f), 0.3f, 0f, Color.black, false);
        Material shell = StadiumMaterial("Stadium_Shell", new Color(0.24f, 0.22f, 0.34f), 0.3f, 0f, Color.black, false);   // dark, so the walls do not glare
        Material structure = StadiumMaterial("Stadium_Structure", new Color(0.3f, 0.32f, 0.37f), 0.2f, 0f, Color.black, false);
        Material metal = StadiumMaterial("Stadium_Metal", new Color(0.16f, 0.17f, 0.2f), 0.6f, 0.6f, Color.black, false);
        Material screen = StadiumMaterial("Stadium_Screen", new Color(0.05f, 0.12f, 0.25f), 0.8f, 0f, new Color(0.15f, 0.55f, 1.1f), false);
        Material ground = StadiumMaterial("Stadium_Ground", new Color(0.12f, 0.3f, 0.12f), 0.05f, 0f, Color.black, false);
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                string n = mats[i] != null ? mats[i].name : "";
                switch (n)
                {
                    case "Material.001": mats[i] = seats; break;
                    case "Material.002": mats[i] = shell; break;
                    case "Material": mats[i] = structure; break;
                    case "Material.008": mats[i] = metal; break;
                    case "Material.009": mats[i] = screen; break;
                    case "Material.003": case "Material.007": case "Material.010": mats[i] = ground; break;      // its pitch, run-off and lines sit under our turf
                    case "Material.004": case "Material.011": case "Material.012":                               // its pitch-side walls and giant goals
                    case "Material.005": case "Material.006": mats[i] = invisible; break;
                    default: mats[i] = shell; break;
                }
            }
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        // temporary colliders so the crowd and fans can be placed on the terraces (removed after the build)
        foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>())
        {
            MeshCollider mc = mf.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            tempColliders.Add(mc);
        }
        Physics.SyncTransforms();
    }

    static void RemoveTempColliders()
    {
        foreach (MeshCollider mc in tempColliders) if (mc != null) UnityEngine.Object.DestroyImmediate(mc);
        tempColliders.Clear();
    }

    static Material StadiumMaterial(string name, Color c, float smooth, float metal, Color emission, bool hidden)
    {
        string path = "Assets/Materials/" + name + ".mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) AssetDatabase.DeleteAsset(path);
        Material m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", smooth);
        m.SetFloat("_Metallic", metal);
        if (emission.maxColorComponent > 0f)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        if (hidden)
        {
            // alpha clipping with zero alpha: draws nothing and casts no shadow
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.5f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.renderQueue = 2450;
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // ------------------------------------------------------------------
    // BALL (real football pattern instead of a plain white sphere)
    // ------------------------------------------------------------------
    static Font LoadFontPath(string path, string fallback)
    {
        Font f = AssetDatabase.LoadAssetAtPath<Font>(path);
        return f != null ? f : LoadFont(fallback);
    }

    // extra kits (unlockables): same body texture layout, different shirt colours
    static Material MakeKit(string name)
    {
        if (!File.Exists(TexDir + name + ".png")) { Debug.LogWarning("SpotKick: kit texture missing: " + TexDir + name + ".png"); return null; }
        return MakeCharMaterial(name, name + ".png", "Player_Body_Normal.png", Color.white, false);
    }

    static Font LoadFont(string name)
    {
        Font f = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/" + name + ".ttf");
        if (f == null) Debug.LogWarning("SpotKick: font not found: Assets/Fonts/" + name + ".ttf - using the built-in font.");
        return f;
    }

    static void ApplyBallMaterial(PenaltyGame game)
    {
        GameObject ball = null;
        foreach (GameObject g in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            if (g.name == "Ball") { ball = g; break; }
        if (ball == null) ball = GameObject.Find("Ball");
        if (ball == null) return;
        Renderer r = ball.GetComponent<Renderer>();
        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "Ball.png");
        if (r == null) return;

        // update Ball.mat in place (deleting and re-creating it could leave the ball pointing at a missing material = pink)
        string path = "Assets/Materials/Ball.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        else m.shader = Shader.Find("Universal Render Pipeline/Lit");
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", 0.55f);
        EditorUtility.SetDirty(m);
        r.sharedMaterial = m;
        game.ballMaterial = m;
    }

    // ------------------------------------------------------------------
    // STADIUM HELPERS
    // ------------------------------------------------------------------
    // set to false if the grass shader looks wrong; the pitch then uses the plain green stripes
    const bool UseGroundShader = true;
    const string GroundFolder = "Assets/VOiD1 Gaming - Football Ground Shader Unity URP/";
    const string GroundMat = GroundFolder + "Material/Shader Graphs_Football Ground ShaderGraph.mat";

    static void SaveGenerated(Object o, string path)
    {
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(o, path);
    }

    static Texture2D LoadTurfTexture(string file, bool stripes)
    {
        string path = "Assets/Textures/Turf/" + file;
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.filterMode = FilterMode.Bilinear;
        ti.alphaIsTransparency = stripes;
        ti.mipmapEnabled = !stripes;
        ti.anisoLevel = stripes ? 0 : 8;
        ti.maxTextureSize = 1024;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Sprite LoadSprite(string path, float border)
    {
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spriteBorder = new Vector4(border, border, border, border);
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static void ImportSprites()
    {
        Hud.CircleSprite = LoadSprite("Assets/Textures/UI/Circle.png", 0f);
        Hud.PanelSprite = LoadSprite("Assets/Textures/UI/Panel.png", 20f);
        Hud.TrophySprite = LoadSprite("Assets/Textures/UI/Trophy.png", 0f);
        Hud.LogoSprite = LoadSprite("Assets/Textures/UI/TopBins_Logo.png", 0f);
        Hud.ButtonSprite = LoadSprite("Assets/Textures/UI/Kenney/PNG/Extra/Default/button_rectangle_depth.png", 16f);
    }

    // tidy parents in the Hierarchy so everything is easy to find
    static void OrganiseHierarchy()
    {
        Group("Environment", "StadiumModel", "Pitch", "Stadium", "Goal", "Fans");
        Group("Characters", "Player", "Rival", "Keeper", "Ball");
        Group("Game", "GameManager");
    }

    static void Group(string groupName, params string[] children)
    {
        GameObject group = new GameObject(groupName);
        foreach (string n in children)
        {
            GameObject c = GameObject.Find(n);
            if (c != null && c.transform.parent == null) c.transform.SetParent(group.transform, true);
        }
    }

    static Texture2D[] LoadClouds()
    {
        List<Texture2D> list = new List<Texture2D>();
        for (int i = 1; i <= 3; i++)
        {
            string path = "Assets/Textures/Clouds/Cloud" + i + ".png";
            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            if (!ti.alphaIsTransparency || ti.wrapMode != TextureWrapMode.Clamp)
            {
                ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
            Texture2D t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (t != null) list.Add(t);
        }
        if (list.Count == 0) Debug.LogWarning("SpotKick: no cloud textures found in Assets/Textures/Clouds.");
        return list.ToArray();
    }

    static Material MakeTurf()
    {
        if (!UseGroundShader) return null;
        Material src = AssetDatabase.LoadAssetAtPath<Material>(GroundMat);
        if (src == null)
        {
            Debug.LogWarning("SpotKick: football ground shader material not found, using plain stripes.");
            return null;
        }

        // the pack ships 4K textures; 1024 is plenty and keeps the WebGL build small
        foreach (string f in new[] { "_Normal.jpg", "AO.jpg", "Base.jpg", "Roughness.jpg" })
        {
            TextureImporter ti = AssetImporter.GetAtPath(GroundFolder + "Grass Texture/" + f) as TextureImporter;
            if (ti != null && ti.maxTextureSize > 1024)
            {
                ti.maxTextureSize = 1024;
                ti.SaveAndReimport();
            }
        }

        string path = "Assets/Materials/Turf.mat";
        Material m = new Material(src);
        // richer greens so the pitch reads as sunny grass
        if (m.HasProperty("Color_53D1B63C")) m.SetColor("Color_53D1B63C", new Color(0.12f, 0.55f, 0.1f, 1f));
        if (m.HasProperty("Color_BA81CAE")) m.SetColor("Color_BA81CAE", new Color(0.3f, 0.72f, 0.16f, 1f));
        if (m.HasProperty("Vector1_83FED326")) m.SetFloat("Vector1_83FED326", 14f);       // number of mowing stripes
        if (m.HasProperty("Vector2_8734B5F")) m.SetVector("Vector2_8734B5F", new Vector4(24f, 16f, 0f, 0f));   // grass tiling
        SaveGenerated(m, path);
        return m;
    }

    // ------------------------------------------------------------------
    // CHARACTER MATERIALS (textures live in Assets/Textures/Characters)
    // ------------------------------------------------------------------
    const string TexDir = "Assets/Textures/Characters/";
    static float calibratedContact = -1f;

    static Texture2D LoadTex(string file, bool normal)
    {
        string path = TexDir + file;
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        bool wantNormal = normal;
        if ((wantNormal && ti.textureType != TextureImporterType.NormalMap) || (!wantNormal && ti.textureType != TextureImporterType.Default))
        {
            ti.textureType = wantNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.maxTextureSize = 2048;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material MakeCharMaterial(string name, string diffuse, string normal, Color tint, bool cutout)
    {
        string path = "Assets/Materials/" + name + ".mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) AssetDatabase.DeleteAsset(path);
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        Material m = new Material(shader);
        Texture2D d = LoadTex(diffuse, false);
        if (d != null) m.SetTexture("_BaseMap", d);
        m.SetColor("_BaseColor", tint);
        if (!string.IsNullOrEmpty(normal))
        {
            Texture2D n = LoadTex(normal, true);
            if (n != null) { m.SetTexture("_BumpMap", n); m.EnableKeyword("_NORMALMAP"); }
        }
        m.SetFloat("_Smoothness", cutout ? 0.1f : 0.15f);
        if (cutout)
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.5f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 0f);
            m.renderQueue = 2450;
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // The FBX files carry their textures inside them and Unity leaves them white, so build real materials.
    static void ApplyCharacterMaterials(GameObject model, bool player)
    {
        Material body, second, hair;
        if (player)
        {
            body = MakeCharMaterial("Player_Body", "Player_Body_Diffuse.png", "Player_Body_Normal.png", Color.white, false);
            second = body;
            hair = MakeCharMaterial("Player_Hair", "Player_Hair_Diffuse.png", null, Color.white, true);
        }
        else
        {
            body = MakeCharMaterial("Keeper_Body", "Keeper_Body_Diffuse.png", "Keeper_Body_Normal.png", Color.white, false);
            // hoodie and pants are a grey atlas, so the colour tint makes it a bright keeper kit
            second = MakeCharMaterial("Keeper_Clothes", "Keeper_Clothes_Diffuse.png", "Keeper_Clothes_Normal.png", new Color(0.95f, 0.8f, 0.05f), false);
            hair = MakeCharMaterial("Keeper_Hair", "Keeper_Hair_Diffuse.png", null, Color.white, true);
        }

        foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                string n = mats[i] != null ? mats[i].name.ToLower() : "";
                if (n.Contains("hair")) mats[i] = hair;
                else if (n.EndsWith("body1")) mats[i] = second;
                else mats[i] = body;
            }
            r.sharedMaterials = mats;
        }
    }

    static void ApplyRivalMaterials(GameObject model)
    {
        Material body = MakeCharMaterial("Rival_Body", "Rival_Body_Diffuse.png", "Player_Body_Normal.png", Color.white, false);
        Material hair = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Player_Hair.mat");
        if (hair == null) hair = MakeCharMaterial("Player_Hair", "Player_Hair_Diffuse.png", null, Color.white, true);
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>())
        {
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                string n = mats[i] != null ? mats[i].name.ToLower() : "";
                mats[i] = n.Contains("hair") ? hair : body;
            }
            r.sharedMaterials = mats;
        }
    }

    // every sky material from the Skybox Sampler pack; the game picks one at random each match
    static Material[] LoadSkies()
    {
        List<Material> list = new List<Material>();
        const string folder = "Assets/TheKnightShift/SkyboxSampler";
        if (AssetDatabase.IsValidFolder(folder))
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                Material m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m != null) list.Add(m);
            }
        }
        list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        if (list.Count == 0) Debug.LogWarning("SpotKick: no skies found in " + folder + " - using the plain daytime sky.");
        else Debug.Log("SpotKick: " + list.Count + " skies found for the random sky.");
        return list.ToArray();
    }

    // Plays the Kick clip in the editor and finds when the kicking foot is moving fastest. That moment is the contact time,
    // and the player is placed so that foot is right behind the ball at that moment.
    static void CalibrateKick(GameObject root, GameObject model)
    {
        calibratedContact = -1f;
        AnimationClip clip = LoadClip("Assets/AnimationsPlayer/Player_Kick.fbx");
        Transform lf = FindBone(model.transform, "LeftFoot");
        Transform rf = FindBone(model.transform, "RightFoot");
        if (clip == null || lf == null || rf == null) return;

        root.transform.position = Vector3.zero;
        root.transform.rotation = Quaternion.identity;
        Vector3 ball = new Vector3(0f, 0.11f, 0f);

        float bestSpeed = 0f, bestT = 0f;
        Vector3 bestPos = Vector3.zero;
        string bestName = "";
        AnimationMode.StartAnimationMode();
        try
        {
            const float step = 1f / 60f;
            Vector3 prevL = Vector3.zero, prevR = Vector3.zero;
            bool first = true;
            for (float t = 0f; t <= clip.length; t += step)
            {
                AnimationMode.SampleAnimationClip(model, clip, t);
                Vector3 l = lf.position, r = rf.position;
                if (!first)
                {
                    float sl = (l.z - prevL.z) / step, sr = (r.z - prevR.z) / step;
                    if (sl > bestSpeed) { bestSpeed = sl; bestT = t; bestPos = l; bestName = "left"; }
                    if (sr > bestSpeed) { bestSpeed = sr; bestT = t; bestPos = r; bestName = "right"; }
                }
                prevL = l; prevR = r; first = false;
            }
        }
        finally
        {
            AnimationMode.StopAnimationMode();
        }

        if (bestSpeed < 1f)
        {
            Debug.LogWarning("SpotKick: could not measure the kick animation, using default player position.");
            root.transform.position = PenaltyGame.PlayerStartAnimated;
            return;
        }

        calibratedContact = bestT;
        // ankle a little behind the ball, in line with it
        Vector3 home = new Vector3(ball.x - bestPos.x, 0f, ball.z - 0.2f - bestPos.z);
        root.transform.position = home;
        Debug.Log("SpotKick: kick foot = " + bestName + ", contact at " + bestT.ToString("0.00") + "s, player placed at " + home);
    }

    static string[] celebrateNames = { "Celebrate" };
    static string[] disappointNames = { "Disappointed" };

    // finds Player_<prefix>*.fbx files in the animations folder and adds a state for each
    static string[] FindReactions(List<string> states, List<string> paths, List<string> returnToIdle, string baseName, string[] prefixes)
    {
        List<string> found = new List<string>();
        if (Directory.Exists("Assets/AnimationsPlayer"))
        {
            foreach (string file in Directory.GetFiles("Assets/AnimationsPlayer", "*.fbx"))
            {
                string fn = Path.GetFileNameWithoutExtension(file);
                bool match = false;
                foreach (string pre in prefixes) if (fn.StartsWith(pre, System.StringComparison.OrdinalIgnoreCase)) match = true;
                if (match) found.Add(file.Replace('\\', '/'));
            }
        }
        found.Sort();
        List<string> names = new List<string>();
        for (int i = 0; i < found.Count; i++)
        {
            string state = i == 0 ? baseName : baseName + (i + 1);
            states.Add(state);
            paths.Add(found[i]);
            returnToIdle.Add(state);
            names.Add(state);
        }
        if (names.Count == 0) names.Add(baseName);
        return names.ToArray();
    }

    static AnimationClip LoadClip(string fbxPath)
    {
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            AnimationClip clip = o as AnimationClip;
            if (clip != null && !clip.name.StartsWith("__preview__")) return clip;
        }
        Debug.LogWarning("SpotKick: no animation clip found in " + fbxPath);
        return null;
    }

    // One state per clip. The game switches state by name (Idle, Kick, DiveLeft ...).
    // ------------------------------------------------------------------
    // WEBGL / ITCH.IO: smaller download, works in phone browsers
    // ------------------------------------------------------------------
    [MenuItem("SpotKick/Prepare WebGL Build (itch.io)")]
    static void PrepareWebGL()
    {
        // big textures shrink for the browser build only (the editor and PC builds keep full size)
        int changed = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            string lower = path.ToLowerInvariant();
            int max = 2048;
            if (lower.Contains("fan")) max = 1024;
            else if (lower.Contains("skybox") || lower.Contains("sky")) max = 2048;
            else if (lower.Contains("/stadium/")) max = 1024;
            else if (lower.Contains("character") || lower.Contains("kit_")) max = 2048;
            else if (ti.textureType == TextureImporterType.Sprite || lower.Contains("/ui/") || lower.Contains("logo")) max = 2048;
            else max = 1024;
            TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings("WebGL");
            if (ps.overridden && ps.maxTextureSize == max) continue;
            ps.overridden = true;
            ps.maxTextureSize = max;
            ps.format = TextureImporterFormat.Automatic;
            ps.textureCompression = TextureImporterCompression.Compressed;
            ti.SetPlatformTextureSettings(ps);
            ti.SaveAndReimport();
            changed++;
        }

        // gzip with the fallback on, so it loads on itch.io without server settings; fill the browser window
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.dataCaching = true;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.None;
        PlayerSettings.WebGL.template = Directory.Exists("Assets/WebGLTemplates/TopBins") ? "PROJECT:TopBins" : "APPLICATION:Default";   // TopBins loading screen
        PlayerSettings.runInBackground = true;
        PlayerSettings.defaultWebScreenWidth = 1280;
        PlayerSettings.defaultWebScreenHeight = 720;
        PlayerSettings.productName = "TopBins";
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();

        EditorUtility.DisplayDialog("TopBins - WebGL",
            "Ready for the browser (" + changed + " textures set to smaller WebGL sizes).\n\n" +
            "1. File > Build Profiles > Web > Switch Platform\n" +
            "2. Build, into a new folder (e.g. Builds/TopBins_WebGL)\n" +
            "3. Zip the CONTENTS of that folder (index.html at the top of the zip)\n" +
            "4. itch.io: Kind of project = HTML, upload the zip, tick 'This file will be played in the browser'\n" +
            "5. Embed options: 'Mobile friendly' ON, orientation Landscape, and turn on the Fullscreen button\n" +
            "6. Viewport 1280 x 720", "OK");
    }

    static AnimatorController BuildController(string path, string[] stateNames, string[] fbxPaths, string[] returnToIdle)
    {
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState idle = null, keeperIdle = null;
        for (int i = 0; i < stateNames.Length; i++)
        {
            AnimatorState state = machine.AddState(stateNames[i]);
            state.motion = LoadClip(fbxPaths[i]);
            if (stateNames[i] == "KeeperIdle") keeperIdle = state;
            if (i == 0)
            {
                idle = state;
                machine.defaultState = state;
            }
            else if (System.Array.IndexOf(returnToIdle, stateNames[i]) >= 0)
            {
                bool dive = stateNames[i] == "DiveLeft" || stateNames[i] == "DiveRight" || stateNames[i] == "Jump"
                            || (stateNames[i].StartsWith("Keeper") && stateNames[i] != "KeeperIdle");
                AnimatorStateTransition back = state.AddTransition(dive && keeperIdle != null ? keeperIdle : idle);
                back.hasExitTime = true;
                back.exitTime = 0.97f;
                back.duration = 0.3f;
            }
        }
        return controller;
    }

    static GameObject AddModel(Transform parent, GameObject modelAsset, string fbxPath, RuntimeAnimatorController controller)
    {
        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, parent);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;

        Animator animator = model.GetComponent<Animator>();
        if (animator == null) animator = model.AddComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;
        if (animator.avatar == null)
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            {
                Avatar avatar = o as Avatar;
                if (avatar != null) animator.avatar = avatar;
            }
        }
        return model;
    }

    // Colliders on the keeper's bones so the ball bounces off his body, arms and hands while he dives.
    static void AddKeeperColliders(Transform model)
    {
        AddBoneCollider(model, "Hips", 0.2f, false);
        AddBoneCollider(model, "Spine2", 0.2f, false);
        AddBoneCollider(model, "Head", 0.13f, true);
        foreach (string side in new[] { "Left", "Right" })
        {
            AddBoneCollider(model, side + "Arm", 0.08f, false);
            AddBoneCollider(model, side + "ForeArm", 0.07f, false);
            AddBoneCollider(model, side + "Hand", 0.15f, true);
            AddBoneCollider(model, side + "UpLeg", 0.1f, false);
            AddBoneCollider(model, side + "Leg", 0.09f, false);
        }
    }

    static Transform FindBone(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>())
            if (t.name == name || t.name.EndsWith(":" + name)) return t;
        return null;
    }

    static void AddBoneCollider(Transform root, string boneName, float radius, bool sphere)
    {
        Transform bone = FindBone(root, boneName);
        if (bone == null) { Debug.LogWarning("SpotKick: bone not found: " + boneName); return; }

        Vector3 s = bone.lossyScale;
        float scale = Mathf.Max(0.0001f, (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f);
        float r = radius / scale;   // radius in the bone's own units

        Rigidbody body = bone.gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;

        if (sphere || bone.childCount == 0)
        {
            SphereCollider sc = bone.gameObject.AddComponent<SphereCollider>();
            sc.radius = r;
            return;
        }

        Transform child = bone.GetChild(0);
        Vector3 d = child.localPosition;
        float worldLength = (child.position - bone.position).magnitude;
        int axis = 1;
        float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
        if (ax >= ay && ax >= az) axis = 0; else if (az >= ay && az >= ax) axis = 2;

        CapsuleCollider cc = bone.gameObject.AddComponent<CapsuleCollider>();
        cc.direction = axis;
        cc.radius = r;
        cc.height = worldLength / scale + r * 2f;
        cc.center = d * 0.5f;
    }

    // ------------------------------------------------------------------
    // SOUNDS
    // ------------------------------------------------------------------
    const string GrassPack = "Assets/Seamless Grass Pattern Textures/Textures/";
    const string CrowdPack = "Assets/Gregor Quendel - Free Crowd Cheering Sounds";

    static Texture2D LoadPackTexture(string path, bool normal)
    {
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return null;
        bool dirty = false;
        if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; dirty = true; }
        if (ti.anisoLevel < 8) { ti.anisoLevel = 8; dirty = true; }
        if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; dirty = true; }
        if (dirty) ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // a sound from the downloaded crowd pack (any file whose name contains 'key'), set up small for the browser build
    static AudioClip LoadPackSound(string key, AudioClip fallback)
    {
        if (!Directory.Exists(CrowdPack)) return fallback;
        foreach (string f in Directory.GetFiles(CrowdPack, "*.wav"))
        {
            if (!Path.GetFileName(f).Contains(key)) continue;
            string path = f.Replace('\\', '/');
            AudioImporter ai = AssetImporter.GetAtPath(path) as AudioImporter;
            if (ai != null)
            {
                AudioImporterSampleSettings ss = ai.defaultSampleSettings;
                if (!ai.forceToMono || ss.compressionFormat != AudioCompressionFormat.Vorbis || ss.loadType != AudioClipLoadType.CompressedInMemory)
                {
                    ai.forceToMono = true;
                    ss.compressionFormat = AudioCompressionFormat.Vorbis;
                    ss.quality = 0.45f;
                    ss.loadType = AudioClipLoadType.CompressedInMemory;
                    ss.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
                    ss.sampleRateOverride = 32000;
                    ai.defaultSampleSettings = ss;
                    ai.loadInBackground = true;
                    ai.SaveAndReimport();
                }
            }
            AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (c != null) return c;
        }
        return fallback;
    }

    static AudioClip LoadSound(string name)
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Sounds/" + name + ".wav");
        if (clip == null) Debug.LogWarning("SpotKick: sound not found: Assets/Sounds/" + name + ".wav");
        return clip;
    }

    static void AssignSounds(PenaltyGame game)
    {
        game.kickSound = LoadSound("Ball_kick");
        game.netSound = LoadSound("Soccer_net");
        game.whistleSound = LoadSound("Referee_whistle");
        game.crowdAmbience = LoadSound("Cheering1");   // quiet crowd loop in the background
        game.goalCheer = LoadSound("Cheering2");       // roar when you score
        game.reactionCheer = LoadSound("Cheering3");   // groan / gasp on a miss or save
        game.postSound = LoadSound("Post_hit");
        game.chantSound = LoadSound("Crowd_chant");
        game.menuMusic = LoadSound("Menu_music");
        game.whooshSound = LoadSound("Replay_whoosh");
        game.clickSound = LoadSound("Ui_click");
        game.whistleShortSound = LoadSound("Whistle_short");
        game.oohSound = LoadSound("Crowd_ooh");
        game.footstepSound = LoadSound("Footstep_grass");
        game.clapChantSound = LoadSound("Clap_chant");
        // real crowd recordings (Gregor Quendel - Free Crowd Cheering Sounds) replace the generated ones when present
        game.crowdAmbience = LoadPackSound("10 - Ambience", game.crowdAmbience);
        game.goalCheer = LoadPackSound("04 - Strong cheering - II", game.goalCheer);
        game.chantSound = LoadPackSound("08 - Rhythmic cheering", game.chantSound);
        game.clapChantSound = LoadPackSound("01 - Strong cheering and strong rhythmic", game.clapChantSound);
        game.saveCheer = LoadPackSound("06 - Soft cheering - II", null);
        game.menuMusic2 = LoadSound("Menu_music_2");
        game.gameMusic = LoadSound("Game_music");
        game.goalHornSound = LoadSound("Goal_horn");
        game.anthemSound = LoadSound("Anthem");
        // commentary: any audio files in Assets/Sounds/Commentary whose name starts with these words
        EnsureFolder("Assets", "Sounds");
        EnsureFolder("Assets/Sounds", "Commentary");
        game.commGoal = LoadCommentary("Goal");
        game.commSave = LoadCommentary("Save");
        game.commMiss = LoadCommentary("Miss");
        game.commPost = LoadCommentary("Post");
        game.commWin = LoadCommentary("Win");
        game.commSudden = LoadCommentary("SuddenDeath");
    }

    static AudioClip[] LoadCommentary(string prefix)
    {
        List<AudioClip> list = new List<AudioClip>();
        const string folder = "Assets/Sounds/Commentary";
        if (Directory.Exists(folder))
        {
            foreach (string file in Directory.GetFiles(folder))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".wav" && ext != ".mp3" && ext != ".ogg") continue;
                if (!Path.GetFileName(file).StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) continue;
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(file.Replace('\\', '/'));
                if (c != null) list.Add(c);
            }
        }
        return list.ToArray();
    }

    // ------------------------------------------------------------------
    static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
    }

    static Material GetOrCreateMaterial(Color c)
    {
        string path = "Assets/Materials/Mat_" + ColorUtility.ToHtmlStringRGBA(c) + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        m = new Material(shader);
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static PhysicsMaterial SavePhysicsMaterial(PhysicsMaterial pm)
    {
        string path = "Assets/PhysicsMaterials/" + pm.name + ".asset";
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(pm, path);
        return pm;
    }

    static void SaveNetMesh()
    {
        GameObject net = GameObject.Find("Net");
        if (net == null) return;
        MeshFilter mf = net.GetComponent<MeshFilter>();
        string path = "Assets/Meshes/NetMesh.asset";
        if (AssetDatabase.LoadAssetAtPath<Object>(path) != null) AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mf.sharedMesh, path);
    }

    static void SaveReticleSprite()
    {
        GameObject r = GameObject.Find("Reticle");
        if (r == null) return;
        string path = "Assets/Textures/Reticle.png";
        Texture2D tex = PenaltyGame.MakeReticleTexture();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path);
        TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spritePixelsPerUnit = 64f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
        }
        r.GetComponent<Image>().sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static void SavePrefab(string objectName)
    {
        GameObject go = GameObject.Find(objectName);
        if (go == null) return;
        PrefabUtility.SaveAsPrefabAssetAndConnect(go, "Assets/Prefabs/" + objectName + ".prefab", InteractionMode.AutomatedAction);
    }
}
#endif
