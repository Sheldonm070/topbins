using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// The stadium around the pitch: tiered stands, a shaded and randomised crowd, animated LED ad boards,
// floodlights, night atmosphere (fog, tone mapping, bloom, depth of field) and goal confetti.
// Built once by PenaltyGame (or SpotKick > Build Game Scene) as real objects under "Stadium".
public class Stadium : MonoBehaviour
{
    // ---- set by the editor tool so generated materials/textures are saved as assets ----
    public static System.Action<Object, string> SaveAsset;
    public static Material TurfMaterial;          // optional: the football ground shader material
    public static Texture2D[] CloudTextures;      // optional: cloud pictures for the sky
    public static Texture2D GrassTexture;         // optional: tileable grass picture for the pitch
    public static Texture2D StripeTexture;        // optional: dark/clear bands for the mowing stripes
    public static Texture2D VariationTexture;
    public static Texture2D GrassNormal;          // optional: normal map for the grass (from a downloaded grass pack)
    public static float GrassTileMeters = 5f;     // how many metres one copy of the grass picture covers
    public static Color GrassTint = Color.white;     // optional: big soft patches across the whole pitch (so the grass never looks tiled)
    public static Texture2D WearTexture;          // optional: worn grass in the goalmouth

    public static Stadium Instance;

    // ---- tweakables ----
    const bool UseDepthOfField = true;            // set false if the WebGL build runs slowly

    // ---- layout (metres). The goal is at z = 11, the camera starts at z = -5.5 ----
    const float PitchHalfX = 27f;
    const float ZFront = -17f;
    const float ZBack = 19f;
    const int Rows = 14;
    const float Rise = 0.55f;
    const float Run = 0.85f;
    const int CrowdVariants = 4;
    const float AdPeriod = 7f;

    // ---- saved in the scene ----
    public string[] adTexts;
    public Color[] adColors;
    public Material adMaterial;
    public Material skyMaterial;
    public Material[] skyboxes;                   // Skybox Sampler materials - one is picked at random for every match
    public static Material[] SkyPool;
    // set by the editor tool when the 3D stadium model (Assets/Stadium) is in the scene:
    // no box stands or towers, the crowd is placed on the model's terraces, bigger turf
    public static bool UseModel;
    const float ModelPitchCentreZ = -41.5f;   // the model's pitch centre (its goal line lines up with ours at z = 11)             // set by the editor tool, copied into 'skyboxes'
    int lastSky = -1;
    public System.Func<Material, bool> skyFilter;   // PenaltyGame limits the skies to the unlocked ones
    public GameObject[] nightOnly;                  // floodlight beams and lamp glow
    public Light[] floodLights;
    [System.NonSerialized] public bool night;

    // ---- state used while playing ----
    [System.NonSerialized] public float baseLevel = 0.3f;   // how lively the crowd is when nothing special happens
    float excitement = 0.3f;
    float sag;
    float waveLife, waveAng;

    Transform[] quads;
    float[] baseY, phase, ampMul, angle;
    Quaternion[] baseRot;

    Material[] boardMat;
    TextMesh[] boardText, boardShadow;
    Material adTextMat, adShadowMat;   // depth-tested, so the board lettering never draws over the players
    Transform[] boardSweep;
    string[] boardLast;
    bool[] sweepOn;

    ParticleSystem[] confetti;
    Transform clouds;

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        Font.textureRebuilt -= OnFontRebuilt;
    }

    void Start()
    {
        SetupCrowd();
        SetupAds();

        Transform conf = transform.Find("Confetti");
        if (conf != null) confetti = conf.GetComponentsInChildren<ParticleSystem>();
        clouds = transform.Find("Clouds");
        SetupScoreboard();
        SetupWeather();
        SetupEffects();
        SetupFlags();

        SetupAtmosphere();   // starts on the sunny sky; PenaltyGame picks a random one when a match starts
    }

    // ==================================================================
    // CROWD: every strip gets its own random slice of the texture, brightness, height and sway
    // ==================================================================
    void SetupCrowd()
    {
        Transform crowd = transform.Find("Crowd");
        if (crowd == null) return;
        int n = crowd.childCount;
        quads = new Transform[n];
        baseY = new float[n];
        phase = new float[n];
        ampMul = new float[n];
        angle = new float[n];
        baseRot = new Quaternion[n];
        MaterialPropertyBlock mpb = new MaterialPropertyBlock();
        for (int i = 0; i < n; i++)
        {
            Transform q = quads[i] = crowd.GetChild(i);
            Vector3 s = q.localScale;
            q.localScale = new Vector3(s.x, s.y * Random.Range(0.95f, 1.08f), 1f);
            Vector3 p = q.position;
            p.y += Random.Range(-0.04f, 0.08f);
            q.position = p;

            baseY[i] = p.y;
            phase[i] = Random.value * 6.28f;
            ampMul[i] = Random.Range(0.55f, 1.5f);
            angle[i] = Mathf.Atan2(p.z - 1f, p.x) * Mathf.Rad2Deg;
            baseRot[i] = q.rotation;

            Renderer r = q.GetComponent<Renderer>();
            if (r == null) continue;
            Color c = r.sharedMaterial != null ? r.sharedMaterial.GetColor("_BaseColor") : Color.white;
            float v = Random.Range(0.82f, 1.12f);
            r.GetPropertyBlock(mpb);
            mpb.SetVector("_BaseMap_ST", new Vector4(1f, 1f, Random.value, 0f));
            mpb.SetColor("_BaseColor", new Color(c.r * v, c.g * v, c.b * v, 1f));
            r.SetPropertyBlock(mpb);
        }
    }

    // ==================================================================
    // AD BOARDS: LED grid, typed text, pulsing colour, sweeping shine
    // ==================================================================
    void SetupAds()
    {
        Transform ads = transform.Find("Ads");
        if (ads == null || adMaterial == null || adTexts == null || adColors == null) return;
        int n = ads.childCount;
        boardMat = new Material[n];
        boardText = new TextMesh[n];
        boardShadow = new TextMesh[n];
        boardSweep = new Transform[n];
        boardLast = new string[n];
        sweepOn = new bool[n];
        for (int i = 0; i < n; i++)
        {
            Transform b = ads.GetChild(i);
            Transform bg = b.Find("Bg");
            if (bg != null)
            {
                boardMat[i] = new Material(adMaterial);   // own copy so each board can pulse on its own
                bg.GetComponent<Renderer>().sharedMaterial = boardMat[i];
            }
            Transform t = b.Find("Text");
            Transform sh = b.Find("Shadow");
            Transform sw = b.Find("Sweep");
            boardText[i] = t != null ? t.GetComponent<TextMesh>() : null;
            boardShadow[i] = sh != null ? sh.GetComponent<TextMesh>() : null;
            if (boardText[i] != null)
            {
                if (adTextMat == null) adTextMat = MakeDepthTextMaterial(boardText[i].font, Color.white);
                boardText[i].GetComponent<MeshRenderer>().sharedMaterial = adTextMat;
                Vector3 tp = boardText[i].transform.localPosition;
                boardText[i].transform.localPosition = new Vector3(tp.x, tp.y, -0.14f);
            }
            if (boardShadow[i] != null)
            {
                if (adShadowMat == null) adShadowMat = MakeDepthTextMaterial(boardShadow[i].font, new Color(0.02f, 0.02f, 0.04f));
                boardShadow[i].GetComponent<MeshRenderer>().sharedMaterial = adShadowMat;
            }
            boardSweep[i] = sw;
            boardLast[i] = null;
        }
        Font.textureRebuilt -= OnFontRebuilt;
        Font.textureRebuilt += OnFontRebuilt;
    }

    // the built-in font material always draws on top of everything (that is how the ad text showed over the players);
    // an alpha-cut unlit material with normal depth testing keeps the letters behind whatever stands in front of them
    static Material MakeDepthTextMaterial(Font f, Color c)
    {
        // Assets/Resources/DepthText.shader reads the letter shapes from the font atlas's alpha, with normal depth testing
        Shader sh = Shader.Find("SpotKick/DepthText");
        if (sh == null) sh = Resources.Load<Shader>("DepthText");
        if (sh == null) return new Material(f.material);   // shader missing: fall back to the always-on-top look
        Material m = new Material(sh);
        m.mainTexture = f.material.mainTexture;
        m.SetColor("_Color", c);
        return m;
    }

    // a dynamic font can move to a new atlas texture as it learns letters; keep the materials pointing at it
    void OnFontRebuilt(Font f)
    {
        if (f == null) return;
        if (adTextMat != null) adTextMat.mainTexture = f.material.mainTexture;
        if (adShadowMat != null) adShadowMat.mainTexture = f.material.mainTexture;
    }

    void UpdateAds()
    {
        if (boardMat == null) return;
        float t = Time.time;
        for (int i = 0; i < boardMat.Length; i++)
        {
            if (boardMat[i] == null || boardText[i] == null) continue;
            float local = t + i * 0.37f;
            int cycle = Mathf.FloorToInt(local / AdPeriod);
            float ph = local - cycle * AdPeriod;
            int idx = (cycle + i) % adTexts.Length;
            string full = adTexts[idx];

            int chars;
            float flash = 1f;
            if (ph < 0.9f) chars = Mathf.CeilToInt(full.Length * ph / 0.9f);               // type on
            else if (ph < 5.6f) chars = full.Length;                                        // hold
            else if (ph < 6.4f)                                                              // blink
            {
                chars = full.Length;
                flash = (((int)((ph - 5.6f) * 8f)) % 2 == 0) ? 1.35f : 0.55f;
            }
            else chars = Mathf.CeilToInt(full.Length * (1f - (ph - 6.4f) / 0.6f));          // wipe off
            chars = Mathf.Clamp(chars, 0, full.Length);
            string s = full.Substring(0, chars);
            if (boardLast[i] != s)
            {
                boardLast[i] = s;
                boardText[i].text = s;
                if (boardShadow[i] != null) boardShadow[i].text = s;
            }

            float pulse = 0.82f + 0.18f * Mathf.Sin(t * 2.5f + i);
            Color c = adColors[idx % adColors.Length] * (pulse * flash);
            c.a = 1f;
            boardMat[i].SetColor("_BaseColor", c);

            if (boardSweep[i] != null)
            {
                float u = Mathf.Repeat(t * 0.45f + i * 0.13f, 2.2f);
                bool on = u < 1f;
                if (on != sweepOn[i])
                {
                    sweepOn[i] = on;
                    boardSweep[i].gameObject.SetActive(on);
                }
                if (on)
                {
                    Vector3 lp = boardSweep[i].localPosition;
                    lp.x = Mathf.Lerp(-1.6f, 1.6f, u);
                    boardSweep[i].localPosition = lp;
                }
            }
        }
    }

    void Update()
    {
        excitement = Mathf.MoveTowards(excitement, baseLevel, Time.deltaTime * 0.35f);
        sag = Mathf.MoveTowards(sag, 0f, Time.deltaTime * 0.35f);
        if (waveLife > 0f)
        {
            waveLife -= Time.deltaTime;
            waveAng += 105f * Time.deltaTime;
        }

        if (quads != null)
        {
            float t = Time.time;
            float freq = 3f + excitement * 6f;
            float amp = 0.012f + excitement * excitement * 0.14f;
            float sway = 0.8f + excitement * 3f;
            for (int i = 0; i < quads.Length; i++)
            {
                float bob = Mathf.Abs(Mathf.Sin(t * freq + phase[i])) * amp * ampMul[i];
                float wb = 0f;
                if (waveLife > 0f)
                {
                    float d = Mathf.Abs(Mathf.DeltaAngle(angle[i], waveAng));
                    wb = Mathf.Clamp01(1f - d / 32f) * Mathf.Min(1f, waveLife);
                }
                Vector3 p = quads[i].position;
                p.y = baseY[i] + bob + wb * 0.22f - sag * 0.1f;
                quads[i].position = p;
                quads[i].rotation = baseRot[i] * Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.3f + phase[i]) * sway);
            }
        }

        UpdateAds();

        if (clouds != null) clouds.Rotate(0f, 0.35f * Time.deltaTime, 0f, Space.World);   // slow drift
        UpdateScoreboard();
        UpdateWeather();
        UpdateFlags();
    }

    // career: your club's name and a chant join the LED boards (null puts the normal adverts back)
    string[] baseAds;
    public void SetClubTexts(string club)
    {
        if (adTexts == null) return;
        if (baseAds == null) baseAds = (string[])adTexts.Clone();
        if (string.IsNullOrEmpty(club)) { adTexts = baseAds; return; }
        string[] words = club.Split(' ');
        string chantWord = words.Length > 1 ? words[words.Length - 1] : club;   // ROVERS, ATHLETIC, CAPITALS, FC...
        if (chantWord == "FC" && words.Length > 1) chantWord = words[words.Length - 2];
        List<string> l = new List<string> { club, chantWord + "! " + chantWord + "!", "COME ON " + chantWord + "!" };
        l.AddRange(baseAds);
        adTexts = l.ToArray();
    }

    // ---- called by PenaltyGame ----
    public void Cheer()
    {
        if (Fans.Instance != null) Fans.Instance.React(true);
        excitement = 1f;
        sag = 0f;
        waveLife = 6f;
        waveAng = -120f;
        if (confetti != null)
            foreach (ParticleSystem ps in confetti) ps.Play();
    }

    public void Groan()
    {
        if (Fans.Instance != null) Fans.Instance.React(false);
        excitement = 0.05f;
        sag = 1f;
    }


    // ==================================================================
    // BIG SCREEN SCOREBOARD (above the stand behind the goal)
    // ==================================================================
    TextMesh sbNames, sbScore, sbLine, sbHeader;
    Renderer sbScreen;
    float sbFlash = 99f;
    Color sbFlashColor = Color.white;
    string sbLineText = "";

    void SetupScoreboard()
    {
        Transform sb = transform.Find("Scoreboard");
        if (sb == null) return;
        Transform t;
        if ((t = sb.Find("Names")) != null) sbNames = t.GetComponent<TextMesh>();
        if ((t = sb.Find("Score")) != null) sbScore = t.GetComponent<TextMesh>();
        if ((t = sb.Find("Line")) != null) sbLine = t.GetComponent<TextMesh>();
        if ((t = sb.Find("Header")) != null) sbHeader = t.GetComponent<TextMesh>();
        if ((t = sb.Find("Screen")) != null) sbScreen = t.GetComponent<Renderer>();
        SetScoreboard("HOME", "AWAY", 0, 0, "ONE SHOT. ONE GOAL.");
    }

    // PenaltyGame keeps this up to date: names, score, and a line of shot dots or a message
    public void SetScoreboard(string left, string right, int s0, int s1, string line)
    {
        if (sbNames != null) sbNames.text = Short(left) + "            " + Short(right);
        if (sbScore != null) sbScore.text = s0 + "  -  " + s1;
        sbLineText = line ?? "";
        if (sbLine != null && sbFlash > 2.5f) sbLine.text = sbLineText;
    }

    // a big flashing word after a goal or a save
    public void FlashScoreboard(string word, Color c)
    {
        sbFlash = 0f;
        sbFlashColor = c;
        if (sbLine != null) sbLine.text = word;
    }

    static string Short(string n)
    {
        if (string.IsNullOrEmpty(n)) return "";
        n = n.ToUpperInvariant();
        return n.Length > 10 ? n.Substring(0, 10) : n;
    }

    void UpdateScoreboard()
    {
        if (sbLine == null) return;
        if (sbFlash < 99f) sbFlash += Time.deltaTime;
        bool flashing = sbFlash < 2.5f;
        bool on = !flashing || Mathf.Repeat(sbFlash, 0.3f) < 0.2f;
        sbLine.color = flashing ? (on ? sbFlashColor : new Color(1f, 1f, 1f, 0.15f)) : new Color(1f, 0.85f, 0.3f);
        if (!flashing && sbLine.text != sbLineText) sbLine.text = sbLineText;
        if (sbHeader != null)
        {
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 2f);
            sbHeader.color = new Color(0.45f * pulse + 0.3f, 0.9f * pulse, 1f);
        }
    }

    // ==================================================================
    // WEATHER: removed (no rain or snow). The field stays so older callers keep working; it is always 0.
    // ==================================================================
    [System.NonSerialized] public int weather;
    bool lowPower;

    void SetupWeather()
    {
        Transform w = transform.Find("Weather");     // an old scene may still hold the rain / snow objects: switch them off
        if (w != null) w.gameObject.SetActive(false);
        weather = 0;
    }

    public void SetWeather(int w) { weather = 0; }

    void UpdateWeather() { }

    // phones that still struggle: level 1 = lower resolution and no shadows, level 2 = no post effects or weather
    public void ReduceQuality(int level)
    {
        UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (level >= 1)
        {
            if (urp != null) { urp.renderScale = 0.6f; urp.shadowDistance = 0f; }
            if (RenderSettings.sun != null) RenderSettings.sun.shadows = LightShadows.None;
        }
        if (level >= 2)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
                if (data != null) { data.renderPostProcessing = false; data.antialiasing = AntialiasingMode.None; }
            }
            Transform cl = transform.Find("Clouds");
            if (cl != null) cl.gameObject.SetActive(false);
        }
    }

    // phones: lighter rendering so it stays smooth in a mobile browser
    public void LowPower()
    {
        lowPower = true;
        UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            urp.msaaSampleCount = 1;
            urp.renderScale = 0.75f;
            urp.shadowDistance = 30f;
            urp.shadowCascadeCount = 1;
        }
        Camera cam = Camera.main;
        if (cam != null)
        {
            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            if (data != null) data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
        }
        Volume vol = FindFirstObjectByType<Volume>();
        if (vol != null && vol.profile != null)
        {
            DepthOfField dof;
            if (vol.profile.TryGet(out dof)) dof.active = false;
            ScreenSpaceLensFlare flare;
            if (vol.profile.TryGet(out flare)) flare.active = false;
        }
        if (floodLights != null) foreach (Light l in floodLights) if (l != null) l.enabled = false;
        if (confetti != null)
            foreach (ParticleSystem ps in confetti) { ParticleSystem.MainModule m = ps.main; m.maxParticles = 30; }
        SetWeather(weather);
    }




    // ==================================================================
    // FLAGS: the cloth ripples (a little wave through the vertices), harder when the crowd is excited
    // ==================================================================
    Mesh[] flagMeshes;
    Vector3[][] flagBase;
    float[] flagPhase;

    void SetupFlags()
    {
        Transform fl = transform.Find("Flags");
        if (fl == null) return;
        List<Mesh> meshes = new List<Mesh>();
        foreach (MeshFilter mf in fl.GetComponentsInChildren<MeshFilter>())
        {
            if (!mf.name.StartsWith("Cloth")) continue;
            Mesh m = Instantiate(mf.sharedMesh);   // each flag waves on its own
            m.MarkDynamic();
            mf.sharedMesh = m;
            meshes.Add(m);
        }
        flagMeshes = meshes.ToArray();
        flagBase = new Vector3[flagMeshes.Length][];
        flagPhase = new float[flagMeshes.Length];
        for (int i = 0; i < flagMeshes.Length; i++) { flagBase[i] = flagMeshes[i].vertices; flagPhase[i] = Random.value * 10f; }
    }

    void UpdateFlags()
    {
        if (flagMeshes == null || lowPower) return;
        float t = Time.time;
        float amp = 0.07f + excitement * 0.12f;
        float speed = 4f + excitement * 5f;
        for (int i = 0; i < flagMeshes.Length; i++)
        {
            Vector3[] b = flagBase[i];
            Vector3[] v = new Vector3[b.Length];
            for (int k = 0; k < b.Length; k++)
            {
                float along = b[k].x;   // 0 at the pole .. 1.6 at the free end
                float w = Mathf.Sin(along * 3.2f - t * speed + flagPhase[i]) * amp * along + Mathf.Sin(b[k].y * 4f + t * 2.3f) * 0.02f * along;
                v[k] = new Vector3(b[k].x, b[k].y - along * along * 0.03f, b[k].z + w);
            }
            flagMeshes[i].vertices = v;
            flagMeshes[i].RecalculateBounds();
        }
    }

    // ==================================================================
    // CAMERA LOOK HELPERS (called by PenaltyGame)
    // ==================================================================
    void SetWarmth(float t)
    {
        Volume vol = FindFirstObjectByType<Volume>();
        WhiteBalance wb;
        if (vol != null && vol.profile != null && vol.profile.TryGet(out wb)) wb.temperature.Override(t);
    }

    float blurNow;
    public void SetMotionBlur(float amount)
    {
        if (lowPower || Mathf.Approximately(amount, blurNow)) return;
        blurNow = amount;
        Volume vol = FindFirstObjectByType<Volume>();
        MotionBlur mb;
        if (vol != null && vol.profile != null && vol.profile.TryGet(out mb)) mb.intensity.Override(amount);
    }

    // close-ups: blur the background behind the face; otherwise the normal long-distance blur
    bool closeFocus;
    public void SetCloseUpFocus(bool on)
    {
        if (on == closeFocus || lowPower) return;
        closeFocus = on;
        Volume vol = FindFirstObjectByType<Volume>();
        DepthOfField dof;
        if (vol == null || vol.profile == null || !vol.profile.TryGet(out dof)) return;
        dof.gaussianStart.Override(on ? 1.6f : 25f);
        dof.gaussianEnd.Override(on ? 6f : 70f);
        dof.gaussianMaxRadius.Override(on ? 1.5f : 1.1f);
    }

    // soft round shadows under the players' feet and the ball (sits them on the grass)
    Transform[] contact;
    public void SetContactShadows(Vector3 a, Vector3 b, Vector3 ballPos, bool show)
    {
        if (contact == null)
        {
            Transform fx = transform.Find("Effects");
            if (fx == null) return;
            contact = new Transform[3];
            for (int i = 0; i < 3; i++) { Transform t = fx.Find("Contact" + i); if (t == null) { contact = null; return; } contact[i] = t; }
        }
        Vector3[] p = { a, b, ballPos };
        for (int i = 0; i < 3; i++)
        {
            bool on = show && p[i].y > -50f;
            if (contact[i].gameObject.activeSelf != on) contact[i].gameObject.SetActive(on);
            if (!on) continue;
            float h = Mathf.Max(0f, p[i].y);
            float size = i == 2 ? Mathf.Lerp(0.35f, 0.15f, Mathf.Clamp01(h / 2f)) : 1.1f;
            contact[i].position = new Vector3(p[i].x, 0.017f, p[i].z);
            contact[i].localScale = new Vector3(size, size, 1f);
            if (i == 2) contact[i].gameObject.SetActive(h < 2.5f);
        }
    }

    // ==================================================================
    // SMALL EFFECTS (called by PenaltyGame)
    // ==================================================================
    ParticleSystem turfFx, dustFx, breathFx;
    Transform[] divots;
    int nextDivot;

    void SetupEffects()
    {
        Transform fx = transform.Find("Effects");
        if (fx == null) return;
        Transform t;
        if ((t = fx.Find("Turf")) != null) turfFx = t.GetComponent<ParticleSystem>();
        if ((t = fx.Find("Dust")) != null) dustFx = t.GetComponent<ParticleSystem>();
        if ((t = fx.Find("Breath")) != null) breathFx = t.GetComponent<ParticleSystem>();
        List<Transform> d = new List<Transform>();
        foreach (Transform c in fx) if (c.name.StartsWith("Divot")) { d.Add(c); c.gameObject.SetActive(false); }
        divots = d.ToArray();
    }

    // bits of grass and a puff of dust where the boot hits the ground
    public void KickTurf(Vector3 pos, Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
        dir.Normalize();
        int n = lowPower ? 6 : 14;
        if (turfFx != null)
        {
            for (int i = 0; i < n; i++)
            {
                ParticleSystem.EmitParams e = new ParticleSystem.EmitParams();
                e.position = pos + Random.insideUnitSphere * 0.08f;
                e.velocity = dir * Random.Range(1f, 3.5f) + Vector3.up * Random.Range(1.2f, 3f) + Random.insideUnitSphere * 0.8f;
                e.startSize = Random.Range(0.02f, 0.05f);
                e.startLifetime = Random.Range(0.6f, 1.1f);
                e.rotation = Random.Range(0f, 360f);
                turfFx.Emit(e, 1);
            }
        }
        if (dustFx != null)
        {
            for (int i = 0; i < 4; i++)
            {
                ParticleSystem.EmitParams e = new ParticleSystem.EmitParams();
                e.position = pos + Random.insideUnitSphere * 0.1f + Vector3.up * 0.05f;
                e.velocity = dir * Random.Range(0.3f, 0.8f) + Vector3.up * Random.Range(0.2f, 0.5f);
                e.startSize = Random.Range(0.25f, 0.45f);
                e.startLifetime = Random.Range(0.8f, 1.3f);
                dustFx.Emit(e, 1);
            }
        }
    }

    // a little cloud of breath in front of a mouth (cold nights)
    public void Breath(Vector3 mouth, Vector3 forward)
    {
        if (breathFx == null) return;
        for (int i = 0; i < 5; i++)
        {
            ParticleSystem.EmitParams e = new ParticleSystem.EmitParams();
            e.position = mouth + forward * 0.08f + Random.insideUnitSphere * 0.02f;
            e.velocity = forward * Random.Range(0.25f, 0.45f) + Vector3.up * 0.06f + Random.insideUnitSphere * 0.05f;
            e.startSize = Random.Range(0.08f, 0.14f);
            e.startLifetime = Random.Range(0.9f, 1.4f);
            breathFx.Emit(e, 1);
        }
    }

    // a scuff in the turf next to the spot after each kick (the oldest one is reused)
    public void AddDivot(Vector3 pos, float yaw)
    {
        if (divots == null || divots.Length == 0) return;
        Transform d = divots[nextDivot];
        nextDivot = (nextDivot + 1) % divots.Length;
        d.gameObject.SetActive(true);
        d.position = new Vector3(pos.x, 0.016f, pos.z);
        d.rotation = Quaternion.Euler(90f, yaw, 0f);
    }

    public void ClearDivots()
    {
        if (divots == null) return;
        foreach (Transform d in divots) d.gameObject.SetActive(false);
        nextDivot = 0;
    }

    // ==================================================================
    // NIGHT ATMOSPHERE + CAMERA LOOK (runtime)
    // ==================================================================
    static T Ensure<T>(VolumeProfile prof) where T : VolumeComponent
    {
        T c;
        if (!prof.TryGet(out c)) c = prof.Add<T>(true);
        c.active = true;
        return c;
    }

    // Bright sunny sky for the menus.
    public void UseDaySky()
    {
        if (skyMaterial != null) RenderSettings.skybox = skyMaterial;
        RenderSettings.fogColor = new Color(0.72f, 0.83f, 0.96f);
        RenderSettings.fogDensity = 0.0016f;
        SetAmbient(Color.white);
        Light sun = RenderSettings.sun;
        if (sun != null)
        {
            sun.color = new Color(1f, 0.96f, 0.88f);
            sun.intensity = 2.2f;
            sun.transform.rotation = Quaternion.Euler(45f, 25f, 0f);
        }
        SetNight(false);
        SetWeather(0);
        SetWarmth(0f);
        DynamicGI.UpdateEnvironment();
    }

    // Every match is played in bright sunshine: the same sunny sky the menus use.
    public void RandomSky()
    {
        UseDaySky();
    }

    public void SetNight(bool on)
    {
        night = on;
        if (nightOnly != null) foreach (GameObject g in nightOnly) if (g != null) g.SetActive(on);
        if (floodLights != null) foreach (Light l in floodLights) if (l != null) l.enabled = on && !lowPower;
        Light sun = RenderSettings.sun;
        if (on && sun != null) sun.intensity = 1.0f;   // the floodlights do most of the work at night
        Volume vol = FindFirstObjectByType<Volume>();
        if (vol != null && vol.profile != null)
        {
            ScreenSpaceLensFlare flare;
            if (vol.profile.TryGet(out flare)) flare.intensity.Override(on ? 0.9f : 0.3f);
            Bloom bloom;
            if (vol.profile.TryGet(out bloom)) bloom.intensity.Override(on ? 0.55f : 0.3f);
        }
    }

    // Fill light no longer comes from the sky picture, so a dark sky can't make the pitch and players gloomy.
    static void SetAmbient(Color tint)
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        // a bit less fill light than before, so the sun and shadows give the picture some shape
        RenderSettings.ambientSkyColor = new Color(0.7f, 0.76f, 0.88f) * tint;
        RenderSettings.ambientEquatorColor = new Color(0.54f, 0.58f, 0.56f) * tint;
        RenderSettings.ambientGroundColor = new Color(0.3f, 0.35f, 0.25f) * tint;
        RenderSettings.ambientIntensity = 1f;
    }

    void SetupAtmosphere()
    {
        // bright sunny day: blue sky, sun, light haze
        if (skyMaterial != null) RenderSettings.skybox = skyMaterial;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0016f;
        RenderSettings.fogColor = new Color(0.72f, 0.83f, 0.96f);
        SetAmbient(Color.white);

        Light[] lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        foreach (Light l in lights)
        {
            if (l.type != LightType.Directional) continue;
            l.transform.rotation = Quaternion.Euler(45f, 25f, 0f);   // sun high, a little behind the goal on the left
            l.color = new Color(1f, 0.96f, 0.88f);
            l.intensity = 2.0f;
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 1f;            // proper sun shadows across the pitch
            RenderSettings.sun = l;
            break;
        }
        DynamicGI.UpdateEnvironment();

        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.farClipPlane = 1000f;
            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.renderPostProcessing = true;
                data.stopNaN = true;   // one bad pixel can't blow the whole picture out to white through the bloom
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;   // smooth edges
                data.antialiasingQuality = AntialiasingQuality.High;
            }
        }

        // sharper picture: 4x MSAA, HDR, crisper and longer-reaching shadows
        UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp != null)
        {
            urp.msaaSampleCount = 4;
            urp.supportsHDR = true;
            urp.renderScale = 1f;
            urp.shadowDistance = 70f;
            urp.shadowCascadeCount = 4;
        }

        Volume vol = FindFirstObjectByType<Volume>();
        if (vol == null)
        {
            GameObject g = new GameObject("StadiumVolume");
            vol = g.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;
        }
        VolumeProfile prof = vol.profile;
        if (prof == null) return;

        Bloom bloom = Ensure<Bloom>(prof);
        bloom.intensity.Override(0.3f);
        bloom.threshold.Override(0.9f);
        bloom.scatter.Override(0.6f);

        Vignette vig = Ensure<Vignette>(prof);
        vig.intensity.Override(0.16f);
        vig.smoothness.Override(0.5f);

        Tonemapping tone = Ensure<Tonemapping>(prof);
        tone.mode.Override(TonemappingMode.ACES);

        // TV-broadcast look: punchy but natural (the old +28 saturation made the grass neon)
        ColorAdjustments adj = Ensure<ColorAdjustments>(prof);
        adj.postExposure.Override(0.2f);
        adj.contrast.Override(16f);
        adj.saturation.Override(6f);

        WhiteBalance wb = Ensure<WhiteBalance>(prof);
        wb.temperature.Override(0f);
        wb.tint.Override(0f);

        // a little motion blur for rockets (only switched up while a power shot is flying)
        MotionBlur mb = Ensure<MotionBlur>(prof);
        mb.intensity.Override(0f);
        mb.quality.Override(MotionBlurQuality.Low);

        // lens flare from the sun and the floodlight lamps (URP screen space lens flare)
        ScreenSpaceLensFlare ssf = Ensure<ScreenSpaceLensFlare>(prof);
        ssf.intensity.Override(0.3f);

        if (UseDepthOfField)
        {
            DepthOfField dof = Ensure<DepthOfField>(prof);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(25f);
            dof.gaussianEnd.Override(70f);
            dof.gaussianMaxRadius.Override(1.1f);
        }
    }

    // ==================================================================
    // BUILDING (editor tool or first run)
    // ==================================================================
    static System.Func<Color, Material> lit;

    static void Save(Object o, string path)
    {
        if (SaveAsset != null) SaveAsset(o, path);
    }

    static Material Unlit(string name, Color c, Texture2D tex, bool cutout)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        Material m = new Material(sh);
        m.SetColor("_BaseColor", c);
        m.color = c;
        if (tex != null) m.SetTexture("_BaseMap", tex);
        if (cutout)
        {
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", 0.5f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetFloat("_Cull", 0f);
            m.renderQueue = 2450;
        }
        Save(m, "Assets/Materials/" + name + ".mat");
        return m;
    }

    static Material UnlitTransparent(string name, Color c, Texture2D tex)
    {
        return UnlitTransparent(name, c, tex, Vector2.one);
    }

    static Material UnlitTransparent(string name, Color c, Texture2D tex, Vector2 tiling)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        Material m = new Material(sh);
        m.SetColor("_BaseColor", c);
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetTextureScale("_BaseMap", tiling);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", 5f);
        m.SetFloat("_DstBlend", 10f);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        Save(m, "Assets/Materials/" + name + ".mat");
        return m;
    }

    // a long cone, open at both ends, pointing along +z (the floodlight beam)
    static Mesh MakeBeamMesh()
    {
        const int seg = 24;
        const float len = 42f, r0 = 2.2f, r1 = 11f;
        Vector3[] v = new Vector3[(seg + 1) * 2];
        Vector2[] uv = new Vector2[v.Length];
        int[] tri = new int[seg * 6];
        for (int i = 0; i <= seg; i++)
        {
            float a = i / (float)seg * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            v[i * 2] = dir * r0;
            v[i * 2 + 1] = dir * r1 + Vector3.forward * len;
            uv[i * 2] = new Vector2(i / (float)seg, 1f);
            uv[i * 2 + 1] = new Vector2(i / (float)seg, 0f);
        }
        for (int i = 0; i < seg; i++)
        {
            int k = i * 6, a = i * 2;
            tri[k] = a; tri[k + 1] = a + 2; tri[k + 2] = a + 1;
            tri[k + 3] = a + 1; tri[k + 4] = a + 2; tri[k + 5] = a + 3;
        }
        Mesh m = new Mesh();
        m.name = "Flood_Beam";
        m.vertices = v;
        m.uv = uv;
        m.triangles = tri;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // bright at the lamp, fading to nothing, with soft streaks around the cone
    static Texture2D MakeBeamTexture()
    {
        const int w = 64, h = 128;
        Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
        t.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float along = y / (float)(h - 1);              // 1 = at the lamp
                float side = Mathf.Sin(x / (float)(w - 1) * Mathf.PI * 8f) * 0.15f + 0.85f;
                float a = Mathf.Pow(along, 2.2f) * side;
                t.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        t.Apply();
        return t;
    }

    static GameObject Prim(PrimitiveType t, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material m, Transform parent)
    {
        GameObject g = GameObject.CreatePrimitive(t);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.SetPositionAndRotation(pos, rot);
        g.transform.localScale = scale;
        Renderer r = g.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        Collider c = g.GetComponent<Collider>();
        if (c != null)
        {
            if (Application.isPlaying) Destroy(c); else DestroyImmediate(c);
        }
        return g;
    }

    // ---------------------------------------------------------------- spectator drawing
    static readonly Color[] SkinTones =
    {
        new Color(0.96f, 0.80f, 0.68f), new Color(0.87f, 0.67f, 0.52f), new Color(0.72f, 0.52f, 0.38f),
        new Color(0.52f, 0.35f, 0.24f), new Color(0.34f, 0.22f, 0.15f)
    };
    static readonly Color[] HairTones =
    {
        new Color(0.07f, 0.05f, 0.04f), new Color(0.22f, 0.13f, 0.07f), new Color(0.5f, 0.34f, 0.17f),
        new Color(0.78f, 0.66f, 0.38f), new Color(0.4f, 0.4f, 0.43f), new Color(0.65f, 0.25f, 0.1f)
    };

    static void Blend(Color[] px, int w, int h, int x, int y, Color c, float a)
    {
        if (y < 0 || y >= h || a <= 0.001f) return;
        x = ((x % w) + w) % w;
        int i = y * w + x;
        Color d = px[i];
        float oa = a + d.a * (1f - a);
        if (oa <= 0.0001f) return;
        px[i] = new Color((c.r * a + d.r * d.a * (1f - a)) / oa,
                          (c.g * a + d.g * d.a * (1f - a)) / oa,
                          (c.b * a + d.b * d.a * (1f - a)) / oa, oa);
    }

    static float SdBox(float x, float y, float hx, float hy, float r)
    {
        float qx = Mathf.Abs(x) - hx + r, qy = Mathf.Abs(y) - hy + r;
        float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
        return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
    }

    static void Box(Color[] px, int w, int h, float cx, float cy, float hx, float hy, float r, Color top, Color bot)
    {
        int x0 = (int)(cx - hx - 2), x1 = (int)(cx + hx + 2), y0 = (int)(cy - hy - 2), y1 = (int)(cy + hy + 2);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float d = SdBox(x + 0.5f - cx, y + 0.5f - cy, hx, hy, r);
                float a = Mathf.Clamp01(0.5f - d) * top.a;
                if (a <= 0f) continue;
                float t = Mathf.InverseLerp(cy - hy, cy + hy, y + 0.5f);
                Blend(px, w, h, x, y, Color.Lerp(bot, top, t), a);
            }
    }

    static void Oval(Color[] px, int w, int h, float cx, float cy, float rx, float ry, Color top, Color bot)
    {
        int x0 = (int)(cx - rx - 2), x1 = (int)(cx + rx + 2), y0 = (int)(cy - ry - 2), y1 = (int)(cy + ry + 2);
        float rmin = Mathf.Min(rx, ry);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float nx = (x + 0.5f - cx) / rx, ny = (y + 0.5f - cy) / ry;
                float rr = Mathf.Sqrt(nx * nx + ny * ny);
                if (rr > 1.15f) continue;
                float a = Mathf.Clamp01((1f - rr) * rmin + 0.5f) * top.a;
                if (a <= 0f) continue;
                Color c = Color.Lerp(bot, top, (ny + 1f) * 0.5f);
                float side = 1f - 0.16f * nx * nx;
                Blend(px, w, h, x, y, new Color(c.r * side, c.g * side, c.b * side, 1f), a);
            }
    }

    static Color Tint(Color c, float k)
    {
        return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a);
    }

    static void DrawPerson(Color[] px, int w, int h, float cx, System.Random rng, float sc, float shade, Color[] shirts, Color[] accents)
    {
        System.Func<float, float, float> R = (a, b) => a + (float)rng.NextDouble() * (b - a);
        float bright = R(0.85f, 1.12f) * shade;

        if (rng.NextDouble() < 0.05)   // empty seat
        {
            Box(px, w, h, cx, 40f, 22f * sc, 40f, 6f, new Color(0.14f, 0.17f, 0.32f, 1f) * shade, new Color(0.08f, 0.1f, 0.2f, 1f) * shade);
            return;
        }

        Color shirt = Tint(shirts[rng.Next(shirts.Length)], bright); shirt.a = 1f;
        Color accent = Tint(accents[rng.Next(accents.Length)], bright); accent.a = 1f;
        Color skin = Tint(SkinTones[rng.Next(SkinTones.Length)], 0.9f + 0.15f * shade); skin.a = 1f;
        Color hair = Tint(HairTones[rng.Next(HairTones.Length)], shade); hair.a = 1f;

        float shoulder = (138f + R(-8f, 8f)) * sc;
        float hy = shoulder + 30f * sc;

        // what this person is doing
        bool armL = false, armR = false, phone = false, flag = false;
        double roll = rng.NextDouble();
        if (roll < 0.26) { armL = armR = true; }
        else if (roll < 0.40) { if (rng.NextDouble() < 0.5) armL = true; else armR = true; }
        else if (roll < 0.45) { armR = true; phone = true; }
        else if (roll < 0.49) { armL = true; flag = true; }
        bool cap = rng.NextDouble() < 0.15, scarf = rng.NextDouble() < 0.15, beard = rng.NextDouble() < 0.12;
        bool bald = rng.NextDouble() < 0.06, hoops = rng.NextDouble() < 0.2, shout = rng.NextDouble() < 0.14;

        // arms behind the body
        for (int side = -1; side <= 1; side += 2)
        {
            bool up = side < 0 ? armL : armR;
            if (!up) continue;
            float ax = cx + side * 27f * sc;
            if (flag)
            {
                Box(px, w, h, ax + 2f, shoulder + 78f * sc, 1.6f, 34f * sc, 0f, new Color(0.45f, 0.35f, 0.25f, 1f) * shade, new Color(0.3f, 0.22f, 0.15f, 1f) * shade);
                Color fc = accent;
                for (int k = 0; k < 12; k++)
                    Box(px, w, h, ax + 6f + k * 4f, shoulder + 100f * sc + Mathf.Sin(k * 0.7f) * 3f, 2.3f, 13f, 0f, fc, Tint(fc, 0.85f));
            }
            Box(px, w, h, ax, shoulder + 24f * sc, 6.5f * sc, 33f * sc, 5f, Tint(shirt, 0.95f), Tint(shirt, 0.7f));
            Oval(px, w, h, ax, shoulder + 62f * sc, 7.5f * sc, 8.5f * sc, Tint(skin, 1.05f), Tint(skin, 0.85f));
            if (phone)
            {
                Oval(px, w, h, ax, shoulder + 80f * sc, 15f, 17f, new Color(0.7f, 0.85f, 1f, 0.22f), new Color(0.7f, 0.85f, 1f, 0.1f));
                Box(px, w, h, ax, shoulder + 80f * sc, 5f, 9f, 2f, new Color(0.92f, 0.97f, 1f, 1f), new Color(0.75f, 0.88f, 1f, 1f));
            }
        }

        // torso
        Box(px, w, h, cx, shoulder * 0.5f, 26f * sc, shoulder * 0.5f, 14f * sc, shirt, Tint(shirt, 0.62f));
        if (hoops)
            for (float by = shoulder - 40f * sc; by > 0f; by -= 26f * sc)
                Box(px, w, h, cx, by, 26f * sc, 6f * sc, 0f, accent, Tint(accent, 0.8f));
        // neck
        Box(px, w, h, cx, shoulder + 5f * sc, 6.5f * sc, 8f * sc, 3f, Tint(skin, 0.9f), Tint(skin, 0.72f));
        if (scarf)
        {
            Box(px, w, h, cx, shoulder + 2f * sc, 17f * sc, 6f * sc, 4f, accent, Tint(accent, 0.8f));
            Box(px, w, h, cx + 8f * sc, shoulder - 14f * sc, 4f * sc, 15f * sc, 2f, accent, Tint(accent, 0.75f));
        }
        // head
        Oval(px, w, h, cx, hy, 15f * sc, 19f * sc, Tint(skin, 1.06f), Tint(skin, 0.8f));
        if (!bald && !cap) Oval(px, w, h, cx, hy + 9f * sc, 15.6f * sc, 12.5f * sc, Tint(hair, 1.1f), Tint(hair, 0.8f));
        if (beard) Oval(px, w, h, cx, hy - 11f * sc, 11f * sc, 9f * sc, Tint(hair, 0.9f), Tint(hair, 0.65f));
        if (cap)
        {
            Oval(px, w, h, cx, hy + 9f * sc, 16.5f * sc, 12f * sc, Tint(accent, 1.05f), Tint(accent, 0.75f));
            Box(px, w, h, cx + 4f * sc, hy + 3f * sc, 17f * sc, 2.6f * sc, 2f, Tint(accent, 0.85f), Tint(accent, 0.6f));
        }
        Color dark = new Color(0.1f, 0.07f, 0.06f, 1f);
        Oval(px, w, h, cx - 5.5f * sc, hy + 1f * sc, 2.3f, 1.8f, dark, dark);
        Oval(px, w, h, cx + 5.5f * sc, hy + 1f * sc, 2.3f, 1.8f, dark, dark);
        if (shout) Oval(px, w, h, cx, hy - 9f * sc, 4.6f * sc, 3.4f * sc, new Color(0.3f, 0.05f, 0.06f, 1f), new Color(0.2f, 0.03f, 0.04f, 1f));
    }

    static Texture2D MakeCrowdTexture(string name, int seed, Color[] shirts, Color[] accents)
    {
        const int W = 2048, H = 256, N = 32;
        Color[] px = new Color[W * H];
        System.Random rng = new System.Random(seed);
        float slot = W / (float)N;
        for (int layer = 0; layer < 2; layer++)        // a darker, smaller row behind, then the front row
            for (int p = 0; p < N; p++)
            {
                float jitter = ((float)rng.NextDouble() - 0.5f) * 20f;
                float cx = slot * (p + 0.5f) + (layer == 0 ? slot * 0.5f : 0f) + jitter;
                DrawPerson(px, W, H, cx, rng, layer == 0 ? 0.88f : 1f, layer == 0 ? 0.68f : 1f, shirts, accents);
            }
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.name = name;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        tex.SetPixels(px);
        tex.Apply(false);
        Save(tex, "Assets/Textures/" + name + ".asset");
        return tex;
    }

    // dot-matrix LED look: bright round cells with dark gaps
    static Texture2D MakeLedTexture()
    {
        const int W = 256, H = 64, Cell = 8;
        Color[] px = new Color[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float fx = (x % Cell) + 0.5f - Cell * 0.5f, fy = (y % Cell) + 0.5f - Cell * 0.5f;
                float d = Mathf.Sqrt(fx * fx + fy * fy);
                float cell = Mathf.Clamp01(1f - (d - 2.6f) / 1.3f);
                int col = x / Cell, row = y / Cell;
                float tone = 0.78f + 0.22f * Mathf.Sin(col * 0.45f + row * 0.7f);
                float v = Mathf.Lerp(0.03f, tone, cell);
                px[y * W + x] = new Color(v, v, v, 1f);
            }
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true);
        tex.name = "Ad_LED";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.SetPixels(px);
        tex.Apply(true);
        Save(tex, "Assets/Textures/Ad_LED.asset");
        return tex;
    }

    static Texture2D MakeSweepTexture()
    {
        const int W = 64, H = 8;
        Color[] px = new Color[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W * 2f - 1f;
                float a = Mathf.Pow(Mathf.Cos(u * Mathf.PI * 0.5f), 2f) * 0.55f;
                px[y * W + x] = new Color(1f, 1f, 1f, a);
            }
        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.name = "Ad_Sweep";
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.SetPixels(px);
        tex.Apply(false);
        Save(tex, "Assets/Textures/Ad_Sweep.asset");
        return tex;
    }

    public static void Build(System.Func<Color, Material> litMaterial)
    {
        if (GameObject.Find("Stadium") != null) return;
        lit = litMaterial;
        if (lit == null)
        {
            Dictionary<Color, Material> cache = new Dictionary<Color, Material>();
            lit = c =>
            {
                Material m;
                if (!cache.TryGetValue(c, out m))
                {
                    m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    m.color = c;
                    cache[c] = m;
                }
                return m;
            };
        }

        GameObject rootGO = new GameObject("Stadium");
        Stadium st = rootGO.AddComponent<Stadium>();
        Transform root = rootGO.transform;
        Transform standsRoot = new GameObject("Stands").transform; standsRoot.SetParent(root, false);
        Transform crowdRoot = new GameObject("Crowd").transform; crowdRoot.SetParent(root, false);
        Transform adsRoot = new GameObject("Ads").transform; adsRoot.SetParent(root, false);
        Transform lightRoot = new GameObject("Floodlights").transform; lightRoot.SetParent(root, false);
        Transform confRoot = new GameObject("Confetti").transform; confRoot.SetParent(root, false);

        // ---- daytime sky ----
        Shader skyShader = Shader.Find("Skybox/Procedural");
        if (skyShader != null)
        {
            Material sky = new Material(skyShader);
            sky.SetFloat("_SunSize", 0.045f);
            sky.SetFloat("_SunSizeConvergence", 5f);
            sky.SetFloat("_AtmosphereThickness", 0.9f);
            sky.SetColor("_SkyTint", new Color(0.5f, 0.55f, 0.65f));
            sky.SetColor("_GroundColor", new Color(0.62f, 0.7f, 0.62f));
            sky.SetFloat("_Exposure", 1.25f);
            Save(sky, "Assets/Materials/Skybox_Day.mat");
            st.skyMaterial = sky;
            RenderSettings.skybox = sky;
        }

        if (SkyPool != null && SkyPool.Length > 0) st.skyboxes = SkyPool;

        // ---- a few clouds on a ring around the stadium, drifting slowly (only with the plain sky; the
        //      Skybox Sampler skies already have their own clouds) ----
        if ((SkyPool == null || SkyPool.Length == 0) && CloudTextures != null && CloudTextures.Length > 0)
        {
            Transform cr = new GameObject("Clouds").transform;
            cr.SetParent(root, false);
            Material[] cm = new Material[CloudTextures.Length];
            for (int i = 0; i < cm.Length; i++) cm[i] = UnlitTransparent("Cloud" + (i + 1), Color.white, CloudTextures[i]);
            System.Random crng = new System.Random(5);
            for (int i = 0; i < 14; i++)
            {
                float az = (float)crng.NextDouble() * 360f;
                float el = 9f + (float)crng.NextDouble() * 32f;
                Vector3 cp = Quaternion.Euler(-el, az, 0f) * Vector3.forward * 300f;
                float cw = 170f + (float)crng.NextDouble() * 170f;
                Prim(PrimitiveType.Quad, "Cloud", cp, Quaternion.LookRotation(cp), new Vector3(cw, cw * 0.5f, 1f), cm[i % cm.Length], cr);
            }
        }

        // ---- turf: real grass texture with mowing stripes ----
        float tHalfX = UseModel ? 64f : PitchHalfX;
        float tZ0 = UseModel ? -115f : ZFront, tZ1 = UseModel ? 30f : ZBack;
        if (GrassTexture != null)
        {
            Shader ls = Shader.Find("Universal Render Pipeline/Lit");
            Material grass = new Material(ls);
            grass.SetTexture("_BaseMap", GrassTexture);
            grass.SetColor("_BaseColor", GrassTint);
            float tile = Mathf.Max(1f, GrassTileMeters);
            grass.SetTextureScale("_BaseMap", new Vector2(tHalfX * 2f / tile, (tZ1 - tZ0) / tile));
            if (GrassNormal != null)
            {
                grass.SetTexture("_BumpMap", GrassNormal);
                grass.SetFloat("_BumpScale", 0.6f);
                grass.EnableKeyword("_NORMALMAP");
            }
            grass.SetFloat("_Smoothness", 0.12f);
            grass.SetFloat("_Metallic", 0f);
            Save(grass, "Assets/Materials/Turf_Grass.mat");
            Vector3 turfScale = new Vector3(tHalfX * 2f / 10f, 1f, (tZ1 - tZ0) / 10f);
            Vector3 turfPos = new Vector3(0f, 0.009f, (tZ0 + tZ1) * 0.5f);
            Prim(PrimitiveType.Plane, "Turf", turfPos, Quaternion.identity, turfScale, grass, root);
            if (VariationTexture != null)
            {
                // big soft light/dark patches over the whole pitch - breaks up the repeat of the grass picture
                Material vary = UnlitTransparent("Turf_Variation", new Color(0.05f, 0.12f, 0.03f, 0.35f), VariationTexture);
                Prim(PrimitiveType.Plane, "TurfVariation", turfPos + new Vector3(0f, 0.0003f, 0f), Quaternion.identity, turfScale, vary, root);
            }
            if (StripeTexture != null)
            {
                // mowing stripes, a bit stronger (like a TV pitch)
                Material bands = UnlitTransparent("Turf_Stripes", new Color(0f, 0.1f, 0f, 0.3f), StripeTexture, new Vector2(1f, (tZ1 - tZ0) / 6f));
                Prim(PrimitiveType.Plane, "TurfStripes", turfPos + new Vector3(0f, 0.0005f, 0f), Quaternion.identity, turfScale, bands, root);
            }
            if (WearTexture != null)
            {
                // worn, scuffed grass in front of the goal (the keeper's patch)
                Material wear = UnlitTransparent("Turf_GoalmouthWear", new Color(0.33f, 0.27f, 0.15f, 0.6f), WearTexture);
                Prim(PrimitiveType.Quad, "GoalmouthWear", new Vector3(0f, 0.0118f, 11f - 1.4f), Quaternion.Euler(90f, 0f, 0f), new Vector3(7.5f, 3f, 1f), wear, root);
            }
        }
        else if (TurfMaterial != null)
            Prim(PrimitiveType.Plane, "Turf", new Vector3(0f, 0.009f, (ZFront + ZBack) * 0.5f), Quaternion.identity,
                 new Vector3(PitchHalfX * 2f / 10f, 1f, (ZBack - ZFront) / 10f), TurfMaterial, root);

        // ---- crowd: four spectator textures with different kit colours ----
        Texture2D[] crowdTex = new Texture2D[CrowdVariants];
        crowdTex[0] = MakeCrowdTexture("Crowd_Red", 11,
            new[] { new Color(0.8f, 0.08f, 0.1f), new Color(0.92f, 0.92f, 0.92f), new Color(0.6f, 0.05f, 0.08f), new Color(0.12f, 0.12f, 0.14f), new Color(0.85f, 0.2f, 0.2f) },
            new[] { new Color(0.95f, 0.8f, 0.15f), new Color(0.95f, 0.95f, 0.95f), new Color(0.1f, 0.1f, 0.12f) });
        crowdTex[1] = MakeCrowdTexture("Crowd_Blue", 29,
            new[] { new Color(0.1f, 0.28f, 0.8f), new Color(0.92f, 0.92f, 0.92f), new Color(0.06f, 0.14f, 0.45f), new Color(0.35f, 0.6f, 0.95f), new Color(0.12f, 0.12f, 0.14f) },
            new[] { new Color(0.95f, 0.5f, 0.1f), new Color(0.95f, 0.95f, 0.95f), new Color(0.85f, 0.1f, 0.12f) });
        crowdTex[2] = MakeCrowdTexture("Crowd_Casual", 47,
            new[] { new Color(0.25f, 0.26f, 0.3f), new Color(0.08f, 0.08f, 0.1f), new Color(0.15f, 0.22f, 0.4f), new Color(0.3f, 0.35f, 0.22f), new Color(0.4f, 0.3f, 0.22f), new Color(0.55f, 0.55f, 0.58f) },
            new[] { new Color(0.8f, 0.1f, 0.12f), new Color(0.1f, 0.3f, 0.8f), new Color(0.2f, 0.6f, 0.3f), new Color(0.9f, 0.9f, 0.9f) });
        crowdTex[3] = MakeCrowdTexture("Crowd_Mixed", 83,
            new[] { new Color(0.92f, 0.92f, 0.92f), new Color(0.95f, 0.8f, 0.15f), new Color(0.15f, 0.55f, 0.3f), new Color(0.9f, 0.45f, 0.1f), new Color(0.1f, 0.5f, 0.55f), new Color(0.8f, 0.3f, 0.5f) },
            new[] { new Color(0.1f, 0.1f, 0.12f), new Color(0.95f, 0.95f, 0.95f), new Color(0.85f, 0.1f, 0.12f) });
        Material[,] crowdMats = new Material[CrowdVariants, Rows];
        string[] names = { "Red", "Blue", "Casual", "Mixed" };
        for (int r = 0; r < Rows; r++)
        {
            float b = Mathf.Lerp(1f, 0.62f, r / (float)(Rows - 1));
            Color tint = new Color(b, b, b, 1f);
            for (int v = 0; v < CrowdVariants; v++)
                crowdMats[v, r] = Unlit("Crowd_" + names[v] + "_Row" + r, tint, crowdTex[v], true);
        }

        float depth = Rows * Run;
        float backLen = (PitchHalfX + depth) * 2f;
        float sideLen = ZBack - ZFront;
        float midZ = (ZBack + ZFront) * 0.5f;
        // home fans (red) behind the goal and on the right, away fans (blue) on the left and behind the camera
        if (UseModel)
        {
            // fill the 3D stadium's terraces (found by raycasting onto the model)
            Physics.SyncTransforms();
            System.Random crng = new System.Random(5);
            AddModelStand(crowdRoot, crowdMats, Vector3.forward, new Vector3(0f, 0f, 17f), 78f, 0, crng);                      // behind the goal
            AddModelStand(crowdRoot, crowdMats, Vector3.right, new Vector3(37f, 0f, ModelPitchCentreZ), 72f, 0, crng);           // right side
            AddModelStand(crowdRoot, crowdMats, Vector3.left, new Vector3(-37f, 0f, ModelPitchCentreZ), 72f, 1, crng);           // left side
            AddModelStand(crowdRoot, crowdMats, Vector3.back, new Vector3(0f, 0f, ModelPitchCentreZ - 58f), 78f, 1, crng);       // far end
        }
        else
        {
            BuildStand(standsRoot, crowdRoot, "BackStand", new Vector3(0f, 0f, ZBack), Vector3.forward, backLen, crowdMats, 0, 1);
            BuildStand(standsRoot, crowdRoot, "FrontStand", new Vector3(0f, 0f, ZFront), Vector3.back, backLen, crowdMats, 1, 2);
            BuildStand(standsRoot, crowdRoot, "RightStand", new Vector3(PitchHalfX, 0f, midZ), Vector3.right, sideLen, crowdMats, 0, 3);
            BuildStand(standsRoot, crowdRoot, "LeftStand", new Vector3(-PitchHalfX, 0f, midZ), Vector3.left, sideLen, crowdMats, 1, 4);
        }

        // ---- LED ad boards ----
        st.adTexts = new[] { "TOPBINS", "SHELDON070", "VORTEX BLAST 3D", "PLAY ON ITCH.IO", "SUDBURY CUP", "ONE SHOT. ONE GOAL." };
        st.adColors = new[]
        {
            new Color(1f, 0.15f, 0.2f), new Color(0.2f, 0.5f, 1f), new Color(0.2f, 0.95f, 0.45f),
            new Color(1f, 0.65f, 0.1f), new Color(0.75f, 0.3f, 1f), new Color(0.1f, 0.9f, 0.95f)
        };
        Texture2D led = MakeLedTexture();
        Texture2D sweepTex = MakeSweepTexture();
        st.adMaterial = Unlit("Ad_LED", Color.white, led, false);
        Material sweepMat = UnlitTransparent("Ad_Sweep", Color.white, sweepTex);
        Material frameMat = lit(new Color(0.05f, 0.05f, 0.06f));
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        for (int i = 0; i < 12; i++)   // behind the goal
            AddBoard(adsRoot, st.adMaterial, sweepMat, frameMat, font, new Vector3(-22f + i * 4f, 0.5f, 16.5f), Vector3.forward);
        if (!UseModel)
            for (int i = 0; i < 12; i++)   // behind the kicker, so the celebration shots have a backdrop
                AddBoard(adsRoot, st.adMaterial, sweepMat, frameMat, font, new Vector3(-22f + i * 4f, 0.5f, ZFront + 1.5f), Vector3.back);
        if (UseModel)
            for (int i = 0; i < 17; i++)   // LED ribbon along the stand wall behind the goal
                AddBoard(adsRoot, st.adMaterial, sweepMat, frameMat, font, new Vector3(-32f + i * 4f, 2.3f, 22.1f), Vector3.forward);
        float sideX = UseModel ? 36.5f : PitchHalfX - 2f;
        int sideCount = UseModel ? 14 : 8;
        for (int i = 0; i < sideCount; i++)    // along both sides
        {
            float z = UseModel ? 8f - i * 4f : -14f + i * 4f;
            AddBoard(adsRoot, st.adMaterial, sweepMat, frameMat, font, new Vector3(sideX, 0.5f, z), Vector3.right);
            AddBoard(adsRoot, st.adMaterial, sweepMat, frameMat, font, new Vector3(-sideX, 0.5f, z), Vector3.left);
        }

        // ---- floodlight towers (switched off in the daytime) ----
        Material pole = lit(new Color(0.6f, 0.62f, 0.66f));
        Material lamp = lit(new Color(0.75f, 0.77f, 0.8f));
        Vector3[] towers = UseModel
            ? new[] { new Vector3(-48f, 44f, 40f), new Vector3(48f, 44f, 40f), new Vector3(-80f, 44f, -25f), new Vector3(80f, 44f, -25f) }   // roof rim
            : new[] { new Vector3(-41f, 0f, -21f), new Vector3(41f, 0f, -21f), new Vector3(-41f, 0f, 24f), new Vector3(41f, 0f, 24f) };
        Vector3 aim = new Vector3(0f, 0f, 3f);
        // night-only pieces: glowing lamp faces, light beams and real spot lights
        Material glow = lit(Color.white);
        if (SaveAsset != null)
        {
            glow = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            glow.SetColor("_BaseColor", Color.white);
            glow.EnableKeyword("_EMISSION");
            glow.SetColor("_EmissionColor", new Color(6f, 5.8f, 5.2f));
            glow.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            Save(glow, "Assets/Materials/Flood_Glow.mat");
        }
        Texture2D beamTex = MakeBeamTexture();
        Save(beamTex, "Assets/Textures/Flood_Beam.asset");
        Material beamMat = UnlitTransparent("Flood_Beam", new Color(1f, 0.97f, 0.88f, 0.16f), beamTex);
        beamMat.SetFloat("_DstBlend", 1f);   // additive
        Mesh beamMesh = MakeBeamMesh();
        Save(beamMesh, "Assets/Meshes/Flood_Beam.asset");
        List<GameObject> nightParts = new List<GameObject>();
        List<Light> spots = new List<Light>();
        foreach (Vector3 tp in towers)
        {
            Vector3 head = UseModel ? tp : tp + new Vector3(0f, 26.5f, 0f);
            if (!UseModel)
                Prim(PrimitiveType.Cylinder, "Pole", tp + new Vector3(0f, 13f, 0f), Quaternion.identity, new Vector3(0.7f, 13f, 0.7f), pole, lightRoot);
            Quaternion face = Quaternion.LookRotation(aim - head);
            Prim(PrimitiveType.Cube, "Lamps", head, face, new Vector3(6f, 3.2f, 0.5f), lamp, lightRoot);

            GameObject glowFace = Prim(PrimitiveType.Quad, "LampGlow", head + face * Vector3.forward * 0.3f, face * Quaternion.Euler(0f, 180f, 0f), new Vector3(5.6f, 2.8f, 1f), glow, lightRoot);
            nightParts.Add(glowFace);
            GameObject beam = new GameObject("Beam");
            beam.transform.SetParent(lightRoot, false);
            beam.transform.SetPositionAndRotation(head, face);
            beam.transform.localScale = new Vector3(1f, 1f, (aim - head).magnitude / 42f);   // reach the pitch
            beam.AddComponent<MeshFilter>().sharedMesh = beamMesh;
            MeshRenderer br = beam.AddComponent<MeshRenderer>();
            br.sharedMaterial = beamMat;
            br.shadowCastingMode = ShadowCastingMode.Off;
            br.receiveShadows = false;
            nightParts.Add(beam);
            GameObject spot = new GameObject("FloodLight");
            spot.transform.SetParent(lightRoot, false);
            spot.transform.SetPositionAndRotation(head, face);
            Light l = spot.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 90f;
            l.spotAngle = 60f;
            l.intensity = 1200f;
            l.color = new Color(1f, 0.97f, 0.9f);
            l.shadows = LightShadows.None;
            l.enabled = false;
            spots.Add(l);

        }

        foreach (GameObject g in nightParts) g.SetActive(false);
        st.nightOnly = nightParts.ToArray();
        st.floodLights = spots.ToArray();

        // ---- big screen scoreboard ----
        BuildScoreboard(root, font, frameMat, led);


        // ---- small effects: turf kicked up on the strike, cold breath, a worn penalty spot and divots ----
        BuildEffects(root, lit);

        // ---- matchday details: photographers behind the goal, TV cameras, dugouts, the fourth official ----
        BuildPitchside(root, lit);

        // ---- flags waving above the fans behind the goal ----
        BuildFlags(root, lit);

        // ---- confetti for goals ----
        Color[] confColors =
        {
            new Color(1f, 0.85f, 0.1f), new Color(0.95f, 0.2f, 0.2f), new Color(0.2f, 0.6f, 1f),
            new Color(0.3f, 0.9f, 0.4f), new Color(1f, 1f, 1f), new Color(1f, 0.45f, 0.8f)
        };
        for (int i = 0; i < confColors.Length; i++) BuildConfetti(confRoot, i, lit(confColors[i]));
    }

    static void AddBoard(Transform parent, Material ledMat, Material sweepMat, Material frameMat, Font font, Vector3 pos, Vector3 outDir)
    {
        Quaternion rot = Quaternion.LookRotation(outDir);
        GameObject board = new GameObject("Board");
        board.transform.SetParent(parent, false);
        board.transform.SetPositionAndRotation(pos, rot);
        Transform bt = board.transform;
        Vector3 fwd = rot * Vector3.forward;

        Prim(PrimitiveType.Cube, "Frame", pos, rot, new Vector3(4.0f, 1.0f, 0.14f), frameMat, bt);
        Prim(PrimitiveType.Cube, "Bg", pos - fwd * 0.075f, rot, new Vector3(3.9f, 0.9f, 0.02f), ledMat, bt);

        GameObject sweep = Prim(PrimitiveType.Quad, "Sweep", pos - fwd * 0.095f, rot, new Vector3(1.1f, 0.9f, 1f), sweepMat, bt);
        sweep.SetActive(false);

        AddText(bt, font, "Shadow", new Vector3(0.025f, -0.025f, -0.1f), new Color(0f, 0f, 0f, 0.75f));
        AddText(bt, font, "Text", new Vector3(0f, 0f, -0.115f), Color.white);
    }

    static void AddText(Transform parent, Font font, string name, Vector3 localPos, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        TextMesh tm = go.AddComponent<TextMesh>();
        tm.font = font;
        tm.text = "";
        tm.fontSize = 100;
        tm.characterSize = 0.04f;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = color;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr == null) mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = font.material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
    }

    static void BuildStand(Transform standsRoot, Transform crowdRoot, string name, Vector3 origin, Vector3 outDir, float length,
                           Material[,] crowdMats, int mainVariant, int seed)
    {
        Quaternion rot = Quaternion.LookRotation(outDir);
        Vector3 along = Vector3.Cross(Vector3.up, outDir);
        Material concrete = lit(new Color(0.55f, 0.56f, 0.58f));
        Material dark = lit(new Color(0.42f, 0.44f, 0.48f));
        System.Random rng = new System.Random(seed * 101 + 7);

        Transform stand = new GameObject(name).transform;
        stand.SetParent(standsRoot, false);

        // terraces: each step is a solid block
        for (int r = 0; r < Rows; r++)
        {
            float top = (r + 1) * Rise;
            Vector3 c = origin + outDir * (r * Run + Run * 0.5f) + Vector3.up * (top * 0.5f);
            Prim(PrimitiveType.Cube, "Step" + r, c, rot, new Vector3(length, top, Run), concrete, stand);
        }

        // back wall and roof
        float depth = Rows * Run;
        float wallH = Rows * Rise + 3f;
        Prim(PrimitiveType.Cube, "BackWall", origin + outDir * (depth + 0.5f) + Vector3.up * (wallH * 0.5f), rot, new Vector3(length, wallH, 1f), dark, stand);
        float roofFrom = depth * 0.35f, roofTo = depth + 1.5f;
        Prim(PrimitiveType.Cube, "Roof", origin + outDir * ((roofFrom + roofTo) * 0.5f) + Vector3.up * (Rows * Rise + 4.5f), rot,
             new Vector3(length, 0.5f, roofTo - roofFrom), dark, stand);

        // spectators: strips standing on each step, facing the pitch
        float segLen = 19.2f;   // 8:1 strip over 2.4 m tall = people are not stretched
        int segs = Mathf.Max(1, Mathf.CeilToInt(length / segLen));
        float segW = length / segs;
        for (int r = 0; r < Rows; r++)
        {
            float top = (r + 1) * Rise;
            for (int s = 0; s < segs; s++)
            {
                float a = -length * 0.5f + (s + 0.5f) * segW;
                Vector3 p = origin + outDir * (r * Run + Run * 0.78f) + along * a + Vector3.up * (top + 0.9f);
                int variant = rng.NextDouble() < 0.55 ? mainVariant : rng.Next(CrowdVariants);
                bool flip = rng.NextDouble() < 0.5;
                Prim(PrimitiveType.Quad, "Crowd", p, rot, new Vector3(flip ? -segW : segW, 2.4f, 1f), crowdMats[variant, r], crowdRoot);
            }
        }
    }

    // Walks outward from the pitch, raycasting down onto the stadium model; every step up (or every couple of
    // metres along a deep terrace) gets a row of crowd. Works for any stadium model with a collider.
    static void AddModelStand(Transform crowdRoot, Material[,] mats, Vector3 outDir, Vector3 start, float halfLen, int mainVariant, System.Random rng)
    {
        Vector3 along = Vector3.Cross(Vector3.up, outDir);
        Quaternion rot = Quaternion.LookRotation(outDir);
        const float segW = 9.6f;
        int segs = Mathf.CeilToInt(halfLen * 2f / segW);
        for (int sIdx = 0; sIdx < segs; sIdx++)
        {
            float a = -halfLen + (sIdx + 0.5f) * segW;
            float lastH = -99f, lastD = -99f;
            int row = 0, onTier = 0;
            List<Vector2> recent = new List<Vector2>();   // (distance, height) of the surfaces just in front
            for (float dd = 0f; dd < 70f; dd += 0.8f)
            {
                Vector3 probe = start + along * a + outDir * dd + Vector3.up * 24f;
                RaycastHit hit;
                if (!Physics.Raycast(probe, Vector3.down, out hit, 30f)) continue;
                if (hit.normal.y < 0.7f || hit.point.y < 0.6f) continue;          // walls, pitch and the ground
                float h = hit.point.y;
                // a parapet (wall top) in the last 3 m would hide this row: stand the people up so they show over it
                float wallTop = -99f;
                for (int q = recent.Count - 1; q >= 0; q--)
                {
                    if (dd - recent[q].x > 3f) break;
                    wallTop = Mathf.Max(wallTop, recent[q].y);
                }
                recent.Add(new Vector2(dd, h));
                if (wallTop > h + 0.6f) h = wallTop - 0.6f;
                bool newTier = Mathf.Abs(h - lastH) > 1.5f;
                if (!newTier && dd - lastD < 1.6f) continue;
                onTier = newTier ? 0 : onTier + 1;
                if (onTier > 3) continue;                                          // deep flat terraces: a few rows is plenty
                lastH = h;
                lastD = dd;
                float lift = onTier * 0.45f;                                       // back rows stand taller so they show
                Vector3 p = hit.point + Vector3.up * (1.0f + lift);
                int variant = rng.NextDouble() < 0.55 ? mainVariant : rng.Next(CrowdVariants);
                bool flip = rng.NextDouble() < 0.5;
                Prim(PrimitiveType.Quad, "Crowd", p, rot, new Vector3(flip ? -segW : segW, 2.4f, 1f), mats[variant, Mathf.Min(row, Rows - 1)], crowdRoot);
                row++;
            }
        }
    }

    static void BuildScoreboard(Transform root, Font font, Material frameMat, Texture2D led)
    {
        // a corner screen up to the left of the goal, above the fans and the LED boards, turned towards the penalty spot.
        // (behind the goal it covered the top of the picture; this spot leaves the goal and the crowd clear)
        Vector3 eye = new Vector3(0f, 1.5f, -5.5f);
        float w = 9f, h = 3.8f;
        Vector3 pos = UseModel ? new Vector3(-15f, 7.6f, 21.2f) : new Vector3(-15f, 7.6f, ZBack - 0.5f);
        Vector3 flat = pos - eye; flat.y *= 0.3f;           // tilted a little down towards the pitch
        Quaternion rot = Quaternion.LookRotation(flat.normalized);

        GameObject sb = new GameObject("Scoreboard");
        sb.transform.SetParent(root, false);
        sb.transform.SetPositionAndRotation(pos, rot);
        Transform st = sb.transform;
        Vector3 fwd = rot * Vector3.forward;
        Prim(PrimitiveType.Cube, "Frame", pos, rot, new Vector3(w + 0.4f, h + 0.4f, 0.4f), frameMat, st);
        Material screen = Unlit("Scoreboard_Screen", new Color(0.05f, 0.06f, 0.14f), led, false);
        screen.SetTextureScale("_BaseMap", new Vector2(4f, 1.7f));
        Prim(PrimitiveType.Quad, "Screen", pos - fwd * 0.21f, rot, new Vector3(w, h, 1f), screen, st);
        // two posts down to the ground so it isn't floating
        float legH = pos.y - h * 0.5f;
        for (int k = -1; k <= 1; k += 2)
        {
            Vector3 lp = pos + rot * new Vector3(k * w * 0.35f, 0f, 0.3f);
            lp.y = legH * 0.5f;
            Prim(PrimitiveType.Cube, k < 0 ? "LegL" : "LegR", lp, rot, new Vector3(0.35f, legH, 0.35f), frameMat, st);
        }

        BigText(st, font, "Header", "TOPBINS", new Vector3(0f, h * 0.36f, -0.27f), 0.03f, new Color(0.45f, 0.9f, 1f));
        BigText(st, font, "Names", "HOME            AWAY", new Vector3(0f, h * 0.17f, -0.27f), 0.04f, Color.white);
        BigText(st, font, "Score", "0  -  0", new Vector3(0f, -h * 0.07f, -0.27f), 0.1f, Color.white);
        BigText(st, font, "Line", "", new Vector3(0f, -h * 0.36f, -0.27f), 0.04f, new Color(1f, 0.85f, 0.3f));
    }

    static void BigText(Transform parent, Font font, string name, string text, Vector3 localPos, float size, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        TextMesh tm = go.AddComponent<TextMesh>();
        tm.font = font;
        tm.text = text;
        tm.fontSize = 100;
        tm.characterSize = size;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = color;
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr == null) mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = font.material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
    }

    // little people and kit made from simple shapes - seen from a distance they read as a real matchday
    static void BuildPitchside(Transform root, System.Func<Color, Material> litMat)
    {
        Transform ps = new GameObject("Pitchside").transform;
        ps.SetParent(root, false);
        Material bib = litMat(new Color(1f, 0.55f, 0.1f));
        Material dark = litMat(new Color(0.12f, 0.12f, 0.14f));
        Material jeans = litMat(new Color(0.18f, 0.22f, 0.35f));
        Material skin = litMat(new Color(0.78f, 0.6f, 0.46f));
        Material metal = litMat(new Color(0.55f, 0.57f, 0.6f));
        Material glass = litMat(new Color(0.2f, 0.25f, 0.3f));
        Material seat = litMat(new Color(0.75f, 0.12f, 0.16f));
        Material white = litMat(new Color(0.92f, 0.92f, 0.94f));
        Material ledGreen = litMat(new Color(0.2f, 1f, 0.4f));

        // photographers kneeling behind the goal line, either side of the goal, long lenses on the pitch
        System.Random rng = new System.Random(3);
        float[] xs = { -12.5f, -10.8f, -9.1f, -7.2f, 7.2f, 9.3f, 11f, 12.8f };
        foreach (float x in xs)
        {
            Vector3 b = new Vector3(x + (float)rng.NextDouble() * 0.4f, 0f, 14.6f + (float)rng.NextDouble() * 0.6f);
            Quaternion face = Quaternion.LookRotation(new Vector3(-x * 0.15f, 0f, -1f));
            Transform p = new GameObject("Photographer").transform;
            p.SetParent(ps, false);
            p.SetPositionAndRotation(b, face);
            Part(p, PrimitiveType.Cube, "Stool", new Vector3(0f, 0.2f, 0.15f), new Vector3(0.35f, 0.4f, 0.35f), dark);
            Part(p, PrimitiveType.Capsule, "Body", new Vector3(0f, 0.72f, 0.1f), new Vector3(0.42f, 0.36f, 0.32f), bib);
            Part(p, PrimitiveType.Cube, "Legs", new Vector3(0f, 0.32f, -0.15f), new Vector3(0.36f, 0.22f, 0.5f), jeans);
            Part(p, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.18f, 0.05f), new Vector3(0.22f, 0.25f, 0.22f), skin);
            Part(p, PrimitiveType.Cube, "Camera", new Vector3(0.02f, 1.16f, -0.18f), new Vector3(0.16f, 0.14f, 0.14f), dark);
            Part(p, PrimitiveType.Cylinder, "Lens", new Vector3(0.02f, 1.15f, -0.45f), new Vector3(0.11f, 0.22f, 0.11f), dark, Quaternion.Euler(90f, 0f, 0f));
        }

        // TV cameras on tripods by the corner flags behind the goal line
        foreach (float x in new[] { -21f, 21f })
        {
            Vector3 b = new Vector3(x, 0f, 13.5f);
            Quaternion face = Quaternion.LookRotation(new Vector3(-x, 0f, -14f));
            Transform c = new GameObject("TVCamera").transform;
            c.SetParent(ps, false);
            c.SetPositionAndRotation(b, face);
            for (int i = 0; i < 3; i++)
            {
                float a = i * 120f * Mathf.Deg2Rad;
                Vector3 foot = new Vector3(Mathf.Cos(a) * 0.35f, 0f, Mathf.Sin(a) * 0.35f);
                Vector3 mid = (foot + new Vector3(0f, 1.3f, 0f)) * 0.5f;
                Part(c, PrimitiveType.Cylinder, "Leg", mid, new Vector3(0.04f, 0.68f, 0.04f), metal, Quaternion.FromToRotation(Vector3.up, new Vector3(0f, 1.3f, 0f) - foot));
            }
            Part(c, PrimitiveType.Cube, "Body", new Vector3(0f, 1.5f, 0.05f), new Vector3(0.3f, 0.32f, 0.6f), dark);
            Part(c, PrimitiveType.Cylinder, "Lens", new Vector3(0f, 1.52f, 0.5f), new Vector3(0.2f, 0.2f, 0.2f), glass, Quaternion.Euler(90f, 0f, 0f));
            // operator
            Part(c, PrimitiveType.Capsule, "Op", new Vector3(0f, 0.9f, -0.55f), new Vector3(0.45f, 0.9f, 0.35f), dark);
            Part(c, PrimitiveType.Sphere, "OpHead", new Vector3(0f, 1.85f, -0.5f), new Vector3(0.23f, 0.26f, 0.23f), skin);
        }

        // two dugouts on the left touchline at halfway, and the fourth official between them
        float tx = UseModel ? -35f : -PitchHalfX + 1.5f;
        float hz = UseModel ? ModelPitchCentreZ : -14f;
        foreach (float dz in new[] { -8f, 8f })
        {
            Transform d = new GameObject("Dugout").transform;
            d.SetParent(ps, false);
            d.position = new Vector3(tx, 0f, hz + dz);
            d.rotation = Quaternion.LookRotation(Vector3.right);   // facing the pitch
            Part(d, PrimitiveType.Cube, "Back", new Vector3(0f, 1f, -0.9f), new Vector3(6f, 2f, 0.1f), glass);
            Part(d, PrimitiveType.Cube, "Roof", new Vector3(0f, 2.05f, -0.2f), new Vector3(6.2f, 0.08f, 1.6f), glass, Quaternion.Euler(-8f, 0f, 0f));
            Part(d, PrimitiveType.Cube, "SideL", new Vector3(-3.05f, 1f, -0.2f), new Vector3(0.08f, 2f, 1.5f), glass);
            Part(d, PrimitiveType.Cube, "SideR", new Vector3(3.05f, 1f, -0.2f), new Vector3(0.08f, 2f, 1.5f), glass);
            for (int i = 0; i < 8; i++)
                Part(d, PrimitiveType.Cube, "Seat", new Vector3(-2.6f + i * 0.74f, 0.5f, -0.5f), new Vector3(0.55f, 0.5f, 0.5f), seat);
            for (int i = 0; i < 3; i++)   // a few subs and coaches on the bench
            {
                float sx = -1.8f + i * 1.5f;
                Part(d, PrimitiveType.Capsule, "Sub", new Vector3(sx, 0.95f, -0.45f), new Vector3(0.42f, 0.45f, 0.32f), i == 1 ? dark : bib);
                Part(d, PrimitiveType.Sphere, "SubHead", new Vector3(sx, 1.5f, -0.42f), new Vector3(0.22f, 0.25f, 0.22f), skin);
            }
        }
        Transform official = new GameObject("FourthOfficial").transform;
        official.SetParent(ps, false);
        official.position = new Vector3(tx + 0.8f, 0f, hz);
        official.rotation = Quaternion.LookRotation(Vector3.right);
        Part(official, PrimitiveType.Capsule, "Body", new Vector3(0f, 0.95f, 0f), new Vector3(0.42f, 0.95f, 0.32f), dark);
        Part(official, PrimitiveType.Sphere, "Head", new Vector3(0f, 1.95f, 0f), new Vector3(0.23f, 0.26f, 0.23f), skin);
        Part(official, PrimitiveType.Cube, "Board", new Vector3(0f, 2.15f, 0.35f), new Vector3(0.8f, 0.5f, 0.06f), dark);
        Part(official, PrimitiveType.Cube, "BoardLED", new Vector3(0f, 2.15f, 0.39f), new Vector3(0.7f, 0.4f, 0.02f), ledGreen);
        Part(official, PrimitiveType.Cube, "Shorts", new Vector3(0f, 0.55f, 0f), new Vector3(0.4f, 0.25f, 0.3f), white);
    }

    static GameObject Part(Transform parent, PrimitiveType t, string name, Vector3 local, Vector3 scale, Material m)
    {
        return Part(parent, t, name, local, scale, m, Quaternion.identity);
    }

    static GameObject Part(Transform parent, PrimitiveType t, string name, Vector3 local, Vector3 scale, Material m, Quaternion localRot)
    {
        GameObject g = GameObject.CreatePrimitive(t);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.localPosition = local;
        g.transform.localRotation = localRot;
        g.transform.localScale = scale;
        Renderer r = g.GetComponent<Renderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.On;
        Collider c = g.GetComponent<Collider>();
        if (c != null) { if (Application.isPlaying) Destroy(c); else DestroyImmediate(c); }
        return g;
    }

    static void BuildFlags(Transform root, System.Func<Color, Material> litMat)
    {
        Transform fl = new GameObject("Flags").transform;
        fl.SetParent(root, false);
        Color[] cols =
        {
            new Color(0.85f, 0.1f, 0.12f), new Color(0.95f, 0.95f, 0.95f), new Color(0.45f, 0.75f, 1f),
            new Color(1f, 0.8f, 0.2f), new Color(0.45f, 0.2f, 0.75f), new Color(0.1f, 0.55f, 0.25f)
        };
        Material[] mats = new Material[cols.Length];
        for (int i = 0; i < cols.Length; i++)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            Material m = new Material(sh);
            m.SetColor("_BaseColor", cols[i]);
            m.SetFloat("_Cull", 0f);          // cloth: both sides
            m.SetFloat("_Smoothness", 0.25f);
            m.doubleSidedGI = true;
            Save(m, "Assets/Materials/Flag_" + i + ".mat");
            mats[i] = m;
        }
        Material pole = litMat(new Color(0.3f, 0.3f, 0.32f));

        // the cloth: a 1.6 x 1.0 grid, pole along its left edge
        const int nx = 9, ny = 5;
        Vector3[] v = new Vector3[nx * ny];
        Vector2[] uv = new Vector2[v.Length];
        int[] tri = new int[(nx - 1) * (ny - 1) * 6];
        for (int y = 0; y < ny; y++)
            for (int x = 0; x < nx; x++)
            {
                v[y * nx + x] = new Vector3(x / (float)(nx - 1) * 1.6f, y / (float)(ny - 1), 0f);
                uv[y * nx + x] = new Vector2(x / (float)(nx - 1), y / (float)(ny - 1));
            }
        int ti = 0;
        for (int y = 0; y < ny - 1; y++)
            for (int x = 0; x < nx - 1; x++)
            {
                int a = y * nx + x;
                tri[ti++] = a; tri[ti++] = a + nx; tri[ti++] = a + 1;
                tri[ti++] = a + 1; tri[ti++] = a + nx; tri[ti++] = a + nx + 1;
            }
        Mesh cloth = new Mesh();
        cloth.name = "Flag_Cloth";
        cloth.vertices = v;
        cloth.uv = uv;
        cloth.triangles = tri;
        cloth.RecalculateNormals();
        cloth.RecalculateBounds();
        Save(cloth, "Assets/Meshes/Flag_Cloth.asset");

        System.Random rng = new System.Random(17);
        for (int i = 0; i < 12; i++)
        {
            float x = -19f + i * 3.45f + (float)(rng.NextDouble() - 0.5) * 1.2f;
            float z = UseModel ? 20.9f + (float)rng.NextDouble() * 0.6f : 18.6f;
            Transform f = new GameObject("Flag").transform;
            f.SetParent(fl, false);
            f.position = new Vector3(x, 0f, z);
            f.rotation = Quaternion.Euler(0f, 180f + (float)(rng.NextDouble() - 0.5) * 50f, 0f);
            float h = 2.6f + (float)rng.NextDouble() * 0.6f;
            Part(f, PrimitiveType.Cylinder, "Pole", new Vector3(0f, h * 0.5f, 0f), new Vector3(0.04f, h * 0.5f, 0.04f), pole);
            GameObject c = new GameObject("Cloth");
            c.transform.SetParent(f, false);
            c.transform.localPosition = new Vector3(0f, h - 1f, 0f);
            c.AddComponent<MeshFilter>().sharedMesh = cloth;
            MeshRenderer mr = c.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mats[rng.Next(mats.Length)];
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    static void BuildEffects(Transform root, System.Func<Color, Material> litMat)
    {
        GameObject fx = new GameObject("Effects");
        fx.transform.SetParent(root, false);

        // soft round puff (dust / breath)
        const int n = 32;
        Texture2D puff = new Texture2D(n, n, TextureFormat.RGBA32, false);
        puff.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = new Vector2(x - n * 0.5f + 0.5f, y - n * 0.5f + 0.5f).magnitude / (n * 0.5f);
                float a = Mathf.Clamp01(1f - d);
                puff.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
            }
        puff.Apply();
        Save(puff, "Assets/Textures/Fx_Puff.asset");

        MakeFx(fx.transform, "Turf", litMat(new Color(0.22f, 0.45f, 0.12f)), 1.6f, 120);
        MakeFx(fx.transform, "Dust", ParticleMat("Fx_Dust", new Color(0.55f, 0.45f, 0.32f, 0.35f), puff), -0.05f, 40);
        MakeFx(fx.transform, "Breath", ParticleMat("Fx_Breath", new Color(1f, 1f, 1f, 0.28f), puff), -0.02f, 60);

        // worn grass round the penalty spot (with a hole in the middle so the white spot still shows)
        const int w = 128;
        Texture2D wear = new Texture2D(w, w, TextureFormat.RGBA32, false);
        wear.wrapMode = TextureWrapMode.Clamp;
        System.Random rng = new System.Random(7);
        float[] noise = new float[w * w];
        for (int i = 0; i < noise.Length; i++) noise[i] = (float)rng.NextDouble();
        for (int y = 0; y < w; y++)
            for (int x = 0; x < w; x++)
            {
                float dx = (x - w * 0.5f) / (w * 0.5f), dy = (y - w * 0.5f) / (w * 0.5f) * 1.25f;   // a bit longer towards the kicker
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d) * 1.4f;
                a *= 0.55f + 0.45f * noise[y * w + x];
                if (d < 0.27f) a *= Mathf.Clamp01((d - 0.2f) / 0.07f);
                wear.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a)));
            }
        wear.Apply();
        Save(wear, "Assets/Textures/Fx_SpotWear.asset");
        Material wearMat = UnlitTransparent("Fx_SpotWear", new Color(0.3f, 0.24f, 0.13f, 0.75f), wear);
        Prim(PrimitiveType.Quad, "SpotWear", new Vector3(0f, 0.0125f, -0.15f), Quaternion.Euler(90f, 0f, 0f), new Vector3(1.3f, 1.6f, 1f), wearMat, fx.transform);

        // soft contact shadows (players + ball), moved every frame by PenaltyGame
        Material blobMat = UnlitTransparent("Fx_ContactShadow", new Color(0f, 0.02f, 0f, 0.45f), puff);
        for (int i = 0; i < 3; i++)
        {
            GameObject cs = Prim(PrimitiveType.Quad, "Contact" + i, new Vector3(0f, 0.017f, 0f), Quaternion.Euler(90f, 0f, 0f), Vector3.one, blobMat, fx.transform);
            cs.SetActive(false);
        }

        // divots: torn-up patches of turf
        Material divotMat = UnlitTransparent("Fx_Divot", new Color(0.24f, 0.17f, 0.09f, 0.9f), puff);
        for (int i = 0; i < 8; i++)
        {
            GameObject dv = Prim(PrimitiveType.Quad, "Divot" + i, new Vector3(0f, 0.016f, -0.3f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.14f, 0.3f, 1f), divotMat, fx.transform);
            dv.SetActive(false);
        }
    }

    // particle material that fades with the particle's colour (falls back to the plain transparent one)
    static Material ParticleMat(string name, Color c, Texture2D tex)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) return UnlitTransparent(name, c, tex);
        Material m = new Material(sh);
        m.SetColor("_BaseColor", c);
        if (tex != null) m.SetTexture("_BaseMap", tex);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", 5f);
        m.SetFloat("_DstBlend", 10f);
        m.SetFloat("_ZWrite", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        Save(m, "Assets/Materials/" + name + ".mat");
        return m;
    }

    static void MakeFx(Transform parent, string name, Material mat, float gravity, int max)
    {
        GameObject g = new GameObject(name);
        g.transform.SetParent(parent, false);
        ParticleSystem ps = g.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.maxParticles = max;
        main.startSpeed = 0f;
        ParticleSystem.EmissionModule em = ps.emission;
        em.enabled = false;
        ParticleSystem.ShapeModule sh = ps.shape;
        sh.enabled = false;
        ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, gravity < 0.5f ? AnimationCurve.Linear(0f, 0.6f, 1f, 1.8f) : AnimationCurve.Linear(0f, 1f, 1f, 0.7f));
        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient gr = new Gradient();
        gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                   new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = gr;
        ParticleSystemRenderer pr = g.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;
    }

    static void BuildConfetti(Transform parent, int index, Material mat)
    {
        GameObject g = new GameObject("Confetti" + index);
        g.transform.SetParent(parent, false);
        g.transform.position = new Vector3(0f, 8f, 12f);
        g.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // shoots downwards
        ParticleSystem ps = g.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 4.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        main.gravityModifier = 0.35f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 80;

        ParticleSystem.EmissionModule em = ps.emission;
        em.enabled = true;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)30) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(16f, 6f, 1f);

        ParticleSystem.RotationOverLifetimeModule rol = ps.rotationOverLifetime;
        rol.enabled = true;
        rol.z = new ParticleSystem.MinMaxCurve(-4f, 4f);

        ParticleSystemRenderer pr = g.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.shadowCastingMode = ShadowCastingMode.Off;
    }
}
