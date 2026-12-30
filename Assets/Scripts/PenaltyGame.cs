using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

// SPOT KICK - Step 1
// Builds the pitch, goal, ball, camera and UI from code, so there is nothing to wire up in the editor.
// It starts by itself when you press Play (see AutoStart).
public class PenaltyGame : MonoBehaviour
{
    // ------------------------------------------------------------------
    // TUNING - change these numbers to change how the game feels
    // ------------------------------------------------------------------
    const float GoalZ = 11f;            // goal line is 11 m from the penalty spot
    const float GoalHalfWidth = 3.66f;  // inside the posts (goal is 7.32 m wide)
    const float GoalHeight = 2.44f;     // inside the crossbar
    const float PostRadius = 0.06f;
    const float BallDiameter = 0.22f;

    const float MinSpeed = 3f;          // ball speed at 0 power (m/s)
    const float MaxSpeed = 36f;         // ball speed at full power
    const float ChargeTime = 1.1f;      // seconds for the power bar to fill once
    const float SweetSpot = 0.68f;      // power that sends the ball exactly where you aimed
    const float SweetWidth = 0.07f;     // size of the green zone on the power bar
    const float LoftBoost = 17f;        // extra upward speed per 1.0 of power ABOVE the sweet spot (skies it)
    const float Wobble = 0.8f;          // metres of sideways error for a completely wrong power
    const float GroundDecel = 10f;      // how fast the ball slows down rolling on grass (m/s per second)
    const float RunUpTime = 0.42f;      // seconds of run-up before the ball is struck
    const float ResultDelay = 2.2f;     // seconds the result is shown before the next kick

    // goalkeeper / CPU difficulty: 0 = easy, 1 = normal, 2 = hard  (chosen in the main menu)
    static readonly string[] DifficultyName = { "EASY", "NORMAL", "HARD" };
    // balance (Nov 2026): EASY should be winnable on your first go, LEGEND hard but fair
    static readonly float[] ReadChance = { 0.12f, 0.38f, 0.58f, 0.68f, 0.76f };  // how often the keeper guesses the right spot
    static readonly float[] Reaction   = { 0.38f, 0.22f, 0.14f, 0.11f, 0.09f };  // seconds before a "reading" keeper starts to dive
    static readonly float[] DiveTime   = { 0.55f, 0.42f, 0.36f, 0.33f, 0.31f };  // seconds a dive takes
    static readonly float[] CpuPowerError = { 0.14f, 0.08f, 0.05f, 0.035f, 0.025f }; // how far the CPU strays from the sweet spot
    static readonly float[] CpuAimInset = { 0.75f, 0.9f, 1f, 1f, 1f };             // easy CPU kickers don't aim as close to the posts
    static readonly string[] DifficultyLabel = { "EASY", "NORMAL", "HARD", "ELITE", "LEGEND" };
    static readonly int[] ShotOptions = { 3, 5, 7 };
    static readonly float[] VolumeLevels = { 1f, 0.75f, 0.5f, 0.25f, 0f };
    public const float KeeperZ = GoalZ - 0.35f;

    // ---- animated characters (Mixamo) ----
    const float DiveSpeed = 1.5f;          // how much faster than normal the keeper's dive plays
    const float DiveSkip = 0.3f;           // seconds of the dive wind-up that are skipped
    const bool SwapKeeperSides = false;    // set to true if the keeper dives the wrong way
    public static readonly Vector3 PlayerStartAnimated = new Vector3(0.4f, 0f, -2.3f);

    // ------------------------------------------------------------------
    enum State { Menu, WalkOut, Aiming, Charging, RunUp, Flying, Result, Replay, Finished }
    enum Outcome { Goal, Saved, Post, Over, Wide, Short, Miss }

    // The editor tool (Assets/Editor/SpotKickSceneBuilder.cs) sets these so that materials and
    // physics materials are saved as real asset files when it builds the scene.
    public static System.Func<Color, Material> MaterialHook;
    public static System.Func<PhysicsMaterial, PhysicsMaterial> PhysicsHook;

    static void Kill(Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
    }

    static PhysicsMaterial Persist(PhysicsMaterial pm)
    {
        return PhysicsHook != null ? PhysicsHook(pm) : pm;
    }

    static Transform FindRoot(string name)
    {
        GameObject g = GameObject.Find(name);
        return g == null ? null : g.transform;
    }

    // set by SpotKick > Build Game Scene (measured from the kick animation)
    public float kickContactTime = 0.65f;   // seconds into the Kick animation when the foot hits the ball
    Vector3 playerHome;                      // where the animated player stands (set by the editor tool)
    float runYaw;                            // the angle the shooter opens up to during the run-up
    bool ballScored;                         // this kick went in: the net now holds the ball
    Vector3 footLocal;                       // where the kicking foot is (relative to the player) at the moment of contact
    bool footReady;
    HumanBodyBones kickFoot = HumanBodyBones.RightFoot;
    float lastFootDist = 99f;

    // ---- goal post shake ----
    Transform[] posts;
    Quaternion[] postBase;
    float postShake;

    // ---- result camera ----
    float resultTotal = 2.2f;

    // ---- intro fly-in, banner pop ----
    float introClock = 99f, introDur = 1.6f;
    Vector3 introStart;
    float messagePop = 99f;

    // ---- sounds (assigned by SpotKick > Build Game Scene) ----
    public AudioClip kickSound, netSound, whistleSound, crowdAmbience, goalCheer, reactionCheer, saveCheer;
    public string[] skinNames;          // extra player skins found by the editor tool (Assets/CharactersPlayer)
    AudioSource sfx, crowd, swell;
    Coroutine swellRoutine;

    // ---- reaction animations: the editor tool lists every Celebrate / Disappointed clip it finds ----
    public string[] celebrateStates = { "Celebrate" };
    public string[] disappointStates = { "Disappointed" };

    // ---- animators (null = the simple stick figures are used) ----
    Animator playerAnim, keeperAnim;
    bool keeperDiveStarted;

    State state = State.Menu;

    // names, who you are, pause, menu page
    string playerName = "PLAYER", cpuName = "CPU", p2Name = "PLAYER 2";
    int gameMode;                 // 0 = 1 player vs CPU, 1 = 2 players (shooter on the mouse, keeper on the keyboard), 2 = Sudbury Cup
    bool twoPlayer { get { return gameMode == 1; } }
    bool tournament { get { return gameMode == 2; } }
    bool career { get { return gameMode == 3; } }
    bool freeKicks { get { return gameMode == 4; } }
    bool keeperChallenge { get { return gameMode == 5; } }
    int tourRound;                // 0 quarter-final, 1 semi-final, 2 final
    static readonly string[] ModeLabel = { "1 PLAYER", "2 PLAYERS", "CUP", "CAREER", "FREE KICKS", "KEEPER CHALLENGE" };
    static readonly string[] RoundName = { "QUARTER-FINAL", "SEMI-FINAL", "FINAL" };
    int cupIndex;                 // 0 Sudbury, 1 Ontario, 2 World (see Progress.Cups)
    Progress.Cup CurCup { get { return Progress.Cups[Mathf.Clamp(cupIndex, 0, Progress.Cups.Length - 1)]; } }
    int Diff
    {
        get
        {
            if (tutorialActive) return 0;
            if (dailyActive) return daily.difficulty;
            if (career) return Progress.CurrentClub().level;
            return tournament ? CurCup.level[Mathf.Clamp(tourRound, 0, 2)] : difficulty;
        }
    }
    Progress.Keeper keeperStyle = Progress.Keeper.Normal;   // CPU keeper personality for this match

    // daily challenge
    bool dailyActive;
    Progress.Daily daily;

    // shot types
    bool shotChip, shotPowerful;       // this kick: panenka chip (quick tap) / power shot (right click held)
    bool lastTopBins;
    const float ChipTapTime = 0.16f;

    // kick feel
    float shakeAmp, slowMoClock, netPunch = 1f;
    float baseFixedDelta = 0.02f;
    TrailRenderer trail;
    float pressure;                    // 0..1, nerves in sudden death: the reticle wobbles

    // unlockables
    public Material[] kits7, kits10;   // [0] = normal kit; set by the editor tool
    Material ballBaseMat;
    public Material ballMaterial;   // Assets/Materials/Ball.mat, set by the editor tool (backup if the renderer loses it)

    // walk-out
    public bool hasWalk;               // the editor tool sets this when Player_Walk.fbx exists
    float walkClock;
    const float WalkDuration = 5f;
    Vector3 walkFromS, walkToS, walkFromK, walkToK;
    int qualityIdx;
    float keeperShuffleX;         // a human keeper can step along the line
    int runUpLabelKey = -1;            // cached HUD text, so it is not rebuilt every frame
    string runUpLabelText;
    int humanNumber = 7;          // 7 = red shirt, 10 = sky blue shirt
    bool paused;
    int menuScreen;
    int nameFocus = -1;
    bool castMode;                // true when both characters exist: the one not shooting plays goalkeeper

    // curved shots
    const float CurveAccel = 16f;   // sideways m/s^2 at full curve
    float curve, curveAccel;

    public Font titleFont, boldFont, bodyFont;

    Camera cam;
    Transform ball;
    Rigidbody rb;

    // the player (simple placeholder figure)
    Transform player, kickLeg, otherLeg;
    float pendingPower, runClock;
    static readonly Vector3 PlayerStart = new Vector3(-1.0f, 0f, -2.4f);
    static readonly Vector3 PlayerKick = new Vector3(-0.45f, 0f, -0.55f);
    static readonly Vector3 CamHome = new Vector3(0f, 1.9f, -5.5f);
    static readonly Vector3 CamHomeLook = new Vector3(0f, 1.1f, GoalZ);

    // goalkeeper
    Transform keeper, armL, armR;
    Rigidbody keeperRb;
    Vector3 keeperPos = new Vector3(0f, 0f, KeeperZ);
    Quaternion keeperRot = Quaternion.identity;
    Vector3 keeperTarget;
    float keeperClock = -1f, keeperDelay, keeperStartX, savedClock;
    bool keeperHit;
    int difficulty = 1;

    // goal net (a mesh we can ripple)
    Mesh netMesh;
    Vector3[] netVerts;
    Vector2[] netBase, netPerp;
    int[] netEdgeA, netEdgeB;
    float[] netDisp, netVel, netBaseZ;
    const int NetCols = 21, NetRows = 11;
    bool netTouched;
    const float NetBackZ = GoalZ + 2f;
    const float NetSag = 0.18f;   // how far the back of the net hangs below the crossbar
    Material baseMaterial;

    Image reticle;
    Hud hud;
    readonly List<int>[] results = { new List<int>(), new List<int>() };
    readonly int[] shots = new int[2];
    readonly int[] score = new int[2];
    int shotsPerSide = 5, shotIdx = 1, volumeIdx = 1;
    bool humanKicking = true;
    bool humanWon;

    // two kickers share the same spot: you (blue) and the computer (#10, light blue)
    Transform playerHuman, rival;    // playerHuman = the #7 character, rival = the #10 character
    Animator animHuman, animRival;

    // CPU turn (you are the goalkeeper)
    Vector3 cpuAim;
    float cpuPower, cpuWait;
    Vector3 diveTarget;
    bool userDived;
    RectTransform powerFill;
    Image powerFillImage;
    Text scoreText, messageText, hintText;
    Font font;

    Rect aimRect;
    Vector3 aimPoint = new Vector3(0f, 1.1f, GoalZ);
    float chargeClock, power;

    int kicks, goals;   // kicks = total shots taken, goals = your goals
    bool hitPost, crossed;
    float shotTimer, resultTimer;
    Vector3 prevPos;

    readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoStart()
    {
        if (FindFirstObjectByType<PenaltyGame>() != null) return;
        new GameObject("PenaltyGame").AddComponent<PenaltyGame>();
    }

    void Start()
    {
        BuildCamera();
        BuildPitch();
        BuildGoal();
        CollectPosts();
        BuildBall();
        BuildPlayer();
        BuildKeeper();
        BuildStadium();
        BuildUI();
        SetupAudio();
        LoadSettings();
        StartCoroutine(MeasureKickFootLater());
        baseFixedDelta = Time.fixedDeltaTime;
        SetupTrail();
        if (Keyboard.current != null) Keyboard.current.onTextInput += OnTextInput;
        if (hud != null && Application.platform == RuntimePlatform.WebGLPlayer) hud.HideButton(Hud.ScreenMain, 5);   // no Quit in a browser
        ResetBall();
        GoMenu(Hud.ScreenMain);
    }

    // ==================================================================
    // CROWD BED + BANNER
    // ==================================================================
    void UpdateCrowdBed()
    {
        float level = 0.3f + Mathf.Min(goals, 5) * 0.06f;   // livelier as the score builds
        float vol = 0.2f + Mathf.Min(goals, 5) * 0.02f;
        if (state == State.Charging || state == State.RunUp) { level = 0.05f; vol = 0.06f; }   // hush before the kick
        else if (state == State.Flying) { level = 0.6f; vol = 0.35f; }
        else if (state == State.Result) { vol = 0.3f; }
        if (crowd != null) crowd.volume = Mathf.MoveTowards(crowd.volume, vol, Time.deltaTime * 0.35f);
        if (Stadium.Instance != null) Stadium.Instance.baseLevel = level;
    }

    void UpdateBannerPop()
    {
        if (messageText == null) return;
        messagePop += Time.deltaTime;
        float k = Mathf.Clamp01(messagePop / 0.4f);
        float s = 1f + 0.9f * (1f - k) * (1f - k);
        messageText.rectTransform.localScale = new Vector3(s, s, 1f);
    }

    // ==================================================================
    // GOAL POSTS SHAKE WHEN HIT
    // ==================================================================
    void CollectPosts()
    {
        Transform goal = FindRoot("Goal");
        if (goal == null) return;
        List<Transform> found = new List<Transform>();
        foreach (Transform t in goal)
            if (t.name == "GoalPost" || t.name == "Crossbar") found.Add(t);
        posts = found.ToArray();
        postBase = new Quaternion[posts.Length];
        for (int i = 0; i < posts.Length; i++) postBase[i] = posts[i].localRotation;
    }

    void UpdatePostShake()
    {
        if (posts == null) return;
        if (postShake > 0.001f)
        {
            postShake *= Mathf.Exp(-3.5f * Time.deltaTime);
            float a = postShake * Mathf.Sin(Time.time * 55f) * 4f;
            for (int i = 0; i < posts.Length; i++)
                posts[i].localRotation = postBase[i] * Quaternion.Euler(a * (i + 1) * 0.5f, 0f, a * 0.6f);
        }
        else if (postShake > 0f)
        {
            postShake = 0f;
            for (int i = 0; i < posts.Length; i++) posts[i].localRotation = postBase[i];
        }
    }

    // ==================================================================
    // SOUND
    // ==================================================================
    void SetupAudio()
    {
        sfx = gameObject.AddComponent<AudioSource>();
        sfx.playOnAwake = false;
        sfx.spatialBlend = 0f;

        swell = gameObject.AddComponent<AudioSource>();
        swell.playOnAwake = false;
        swell.spatialBlend = 0f;

        crowd = gameObject.AddComponent<AudioSource>();
        crowd.playOnAwake = false;
        crowd.spatialBlend = 0f;
        crowd.loop = true;
        crowd.volume = 0.22f;
        if (crowdAmbience != null)
        {
            crowd.clip = crowdAmbience;
            crowd.time = Random.Range(0f, Mathf.Max(0f, crowdAmbience.length - 1f));
            crowd.Play();
        }
        diveSound = Resources.Load<AudioClip>("Sfx/Keeper_dive");
        gloveSound = Resources.Load<AudioClip>("Sfx/Glove_save");
        bounceSound = Resources.Load<AudioClip>("Sfx/Ball_bounce");
        hoverSound = Resources.Load<AudioClip>("Sfx/Ui_hover");
        selectSound = Resources.Load<AudioClip>("Sfx/Ui_select");
        swishSound = Resources.Load<AudioClip>("Sfx/Menu_swish");
        AudioClip menuSoundClip = Resources.Load<AudioClip>("Sfx/Menu_sound");   // the user's own menu track
        if (menuSoundClip != null) { menuMusic = menuSoundClip; menuMusic2 = null; }
        PreloadAudio();
        music = MakeSource(true, menuMusic);
        menuTracks.Clear();
        if (menuMusic != null) menuTracks.Add(menuMusic);
        if (menuMusic2 != null) menuTracks.Add(menuMusic2);
        gameMusicSrc = MakeSource(true, gameMusic);
        chant = MakeSource(true, chantSound);
        stepSrc = MakeSource(false, null);
        voice = MakeSource(false, null);
    }

    void PlaySound(AudioClip clip, float volume)
    {
        if (clip != null && sfx != null) sfx.PlayOneShot(clip, volume);
    }

    // plays a short burst of a long crowd recording, fading in and out
    void CrowdSwell(AudioClip clip, float seconds, float volume)
    {
        if (clip == null || swell == null) return;
        if (swellRoutine != null) StopCoroutine(swellRoutine);
        swellRoutine = StartCoroutine(SwellRoutine(clip, seconds, volume));
    }

    IEnumerator SwellRoutine(AudioClip clip, float seconds, float volume)
    {
        swell.Stop();
        swell.clip = clip;
        swell.time = Random.Range(0f, Mathf.Max(0f, clip.length - seconds - 1f));
        swell.volume = 0f;
        swell.Play();
        float t = 0f;
        while (t < seconds)
        {
            t += Time.deltaTime;
            float fadeIn = Mathf.Clamp01(t / 0.4f);
            float fadeOut = Mathf.Clamp01((seconds - t) / 0.9f);
            swell.volume = volume * Mathf.Min(fadeIn, fadeOut);
            yield return null;
        }
        swell.Stop();
    }

    // Used by the editor tool (SpotKick > Build Game Scene) to create everything as real scene objects.
    public void EditorBuildWorld()
    {
        BuildCamera();
        BuildPitch();
        BuildGoal();
        BuildBall();
        BuildPlayer();
        BuildKeeper();
        BuildStadium();
        BuildUI();
    }

    void BuildStadium()
    {
        Stadium.Build(GetMat);
    }

    void OnDestroy()
    {
        if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        Cursor.visible = true;
    }

    // ==================================================================
    // UPDATE LOOP
    // ==================================================================
    // ------------------------------------------------------------------
    // WHO IS PLAYING
    // ------------------------------------------------------------------
    // side 0 = you (player 1), side 1 = the computer or player 2
    bool ShooterIsHuman { get { return humanKicking || twoPlayer; } }
    bool KeeperIsHuman { get { return !humanKicking || twoPlayer; } }
    string OppName { get { return twoPlayer ? p2Name : (tournament ? CurCup.opponents[Mathf.Clamp(tourRound, 0, 2)] : (career ? Progress.CareerOpponent() : cpuName)); } }
    string ShooterName { get { return humanKicking ? playerName : OppName; } }
    string KeeperName { get { return humanKicking ? OppName : playerName; } }

    // ------------------------------------------------------------------
    // KEY BINDINGS (Settings > Controls)
    // ------------------------------------------------------------------
    enum Act { CurveLeft, CurveRight, KeeperLeft, KeeperRight, KeeperJump, KeeperDive, Pause }
    const int ActCount = 7;
    static readonly Key[] DefaultPrimary = { Key.A, Key.D, Key.A, Key.D, Key.W, Key.Space, Key.P };
    static readonly Key[] DefaultAlt = { Key.LeftArrow, Key.RightArrow, Key.LeftArrow, Key.RightArrow, Key.UpArrow, Key.RightCtrl, Key.None };
    readonly Key[,] binds = new Key[ActCount, 2];
    int rebindAct = -1, rebindSlot;

    bool Held(Keyboard kb, Act a)
    {
        if (PadHeld(a)) return true;
        if (kb == null) return false;
        for (int slot = 0; slot < 2; slot++)
        {
            Key k = binds[(int)a, slot];
            if (k != Key.None && kb[k].isPressed) return true;
        }
        return false;
    }

    bool Pressed(Keyboard kb, Act a)
    {
        if (PadPressed(a)) return true;
        if (kb == null) return false;
        for (int slot = 0; slot < 2; slot++)
        {
            Key k = binds[(int)a, slot];
            if (k != Key.None && kb[k].wasPressedThisFrame) return true;
        }
        return false;
    }

    static string KeyName(Key k)
    {
        if (k == Key.None) return "-";
        try
        {
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                string n = kb[k].displayName;
                if (!string.IsNullOrEmpty(n)) return n.ToUpperInvariant();
            }
        }
        catch (System.Exception) { }
        return k.ToString().ToUpperInvariant();
    }

    void LoadBindings()
    {
        for (int a = 0; a < ActCount; a++)
            for (int slot = 0; slot < 2; slot++)
            {
                Key def = slot == 0 ? DefaultPrimary[a] : DefaultAlt[a];
                int v = PlayerPrefs.GetInt("SpotKick.Key" + a + "_" + slot, (int)def);
                binds[a, slot] = System.Enum.IsDefined(typeof(Key), v) ? (Key)v : def;
            }
    }

    void SaveBindings()
    {
        for (int a = 0; a < ActCount; a++)
            for (int slot = 0; slot < 2; slot++)
                PlayerPrefs.SetInt("SpotKick.Key" + a + "_" + slot, (int)binds[a, slot]);
        PlayerPrefs.Save();
    }

    void ResetBindings()
    {
        for (int a = 0; a < ActCount; a++) { binds[a, 0] = DefaultPrimary[a]; binds[a, 1] = DefaultAlt[a]; }
        SaveBindings();
    }

    void RefreshBindings()
    {
        if (hud == null) return;
        for (int a = 0; a < ActCount; a++)
            for (int slot = 0; slot < 2; slot++)
                hud.SetBinding(a, slot, KeyName(binds[a, slot]), rebindAct == a && rebindSlot == slot);
    }

    string ShootHelp()
    {
        if (ptrSource == PtrTouch) return "Touch the goal to aim. Hold to charge, let go in the gold zone. Slide to adjust.  < > bend it, POWER for a rocket.";
        if (ptrSource == PtrPad) return "Left stick aims.  Hold A or RT, release in the gold zone.  LB / RB or right stick bend it.  Hold X for a power shot.";
        return "Move the mouse to aim.  Hold LEFT CLICK, release in the gold zone.  WHEEL or "
             + KeyName(binds[(int)Act.CurveLeft, 0]) + " / " + KeyName(binds[(int)Act.CurveRight, 0]) + " bend it.  Hold RIGHT CLICK for power.";
    }

    string KeeperKeysText()
    {
        if (ptrSource == PtrTouch && !twoPlayer) return "Tap where you want to dive.";
        if (ptrSource == PtrPad && !twoPlayer) return "Left stick moves, A dives, Y jumps (or aim the cursor and press A).  Y before the kick = mind games!";
        if (twoPlayer && Gamepad.all.Count >= 2) return "Left stick moves, A dives, Y jumps.  Y before the kick = mind games!";
        return KeyName(binds[(int)Act.KeeperLeft, 0]) + " / " + KeyName(binds[(int)Act.KeeperRight, 0]) + " MOVE     "
             + KeyName(binds[(int)Act.KeeperDive, 0]) + " DIVE (hold a direction)     "
             + KeyName(binds[(int)Act.KeeperJump, 0]) + " JUMP  (before the kick: mind games!)";
    }

    // ------------------------------------------------------------------
    // UPDATE LOOP
    // ------------------------------------------------------------------
    void Update()
    {
        Mouse mouse = Mouse.current;
        Keyboard kb = Keyboard.current;
        UpdatePointer();
        UpdateMobile();
        UpdatePerf();
        if (resetArmed > 0f)
        {
            resetArmed -= Time.unscaledDeltaTime;
            if (resetArmed <= 0f) RefreshMenuLabels();
        }
        bool pressed = ptrDown;
        // on-screen touch buttons (curve, power, pause) take the touch before the game does
        if (ptrSource == PtrTouch && hud != null && (ptrDown || touchOnButton))
        {
            if (ptrDown)
            {
                int tb = hud.TouchButtonAt(ptrPos);
                if (tb >= 0) { touchOnButton = true; OnTouchButton(tb); }
            }
            if (touchOnButton)
            {
                pressed = false;
                ptrDown = false;
                ptrHeldBlocked = true;
                if (ptrUp || !ptrHeld) touchOnButton = false;
                ptrUp = false;
            }
        }
        else ptrHeldBlocked = false;

        if (paused)
        {
            UpdatePause(mouse, kb, pressed);
            return;
        }
        bool inMatch = state == State.WalkOut || state == State.Aiming || state == State.Charging || state == State.RunUp || state == State.Flying || state == State.Result || state == State.Replay;
        if (inMatch && ((kb != null && kb.escapeKey.wasPressedThisFrame) || Pressed(kb, Act.Pause)))
        {
            Pause();
            return;
        }

        UpdateMusic();
        UpdateKickFeel();
        if (state != State.Replay && state != State.WalkOut)
        {
            UpdateKeeper();
            UpdateNet(Time.deltaTime);
        }
        UpdatePostShake();
        UpdateCrowdBed();
        UpdateBannerPop();
        if (hud != null)
        {
            hud.charging = state == State.Charging;
            hud.showPower = ShooterIsHuman && (state == State.Aiming || state == State.Charging || state == State.RunUp);
            hud.cinematic = (state == State.Aiming && faceClock < FaceCamDur) || state == State.Replay || (state == State.Result && playerAnim != null && (resultTotal - resultTimer) > 1.1f);
            hud.power01 = power;
            hud.curve01 = curve;
            hud.powerShot = state == State.Charging && PowerHeld();
            hud.touchMode = ptrSource == PtrTouch;
            hud.touchPower = touchPowerArmed;
            if (ShooterIsHuman && (state == State.Aiming || state == State.Charging) && playerAnim != null)
            {
                int runKey = humanRunStyle * 8 + (ptrSource == PtrTouch ? 1 : ptrSource == PtrPad ? 2 : 0);
                if (runKey != runUpLabelKey || runUpLabelText == null)
                {
                    runUpLabelKey = runKey;
                    runUpLabelText = "RUN-UP:  " + RunStyleName[humanRunStyle] + "   " + RunStyleKey();
                }
                hud.runUpLabel = runUpLabelText;
            }
            else hud.runUpLabel = "";
            hud.touchShooting = ShooterIsHuman && (state == State.Aiming || state == State.Charging);
            hud.pressure01 = ShooterIsHuman && (state == State.Aiming || state == State.Charging) ? PressureNow : 0f;
        }

        UpdateKeeperTrick();
        UpdateWall();
        switch (state)
        {
            case State.Menu:
                UpdateMenu(mouse, kb, pressed);
                UpdateMenuReel();
                break;

            case State.WalkOut:
                UpdateWalkOut(pressed);
                break;

            case State.Aiming:
                if (ShooterIsHuman)
                {
                    UpdateAim(mouse);
                    AlignShooter(new Vector3(0f, 1f, GoalZ), false);   // stays square on: no clue where it's going
                    HandleCurveInput(mouse, kb);
                    HandleRunStyleInput(mouse, kb);
                    if (tutorialActive && !TutorialAllowsShot()) pressed = false;
                    if (faceClock < FaceCamDur && pressed) { faceClock = 99f; pressed = false; }   // click skips the close-up
                    if (pressed)
                    {
                        chargeClock = 0f;
                        state = State.Charging;
                    }
                }
                else
                {
                    AlignShooter(new Vector3(0f, 1f, GoalZ), false);
                    if (faceClock >= FaceCamDur) cpuWait -= Time.deltaTime;   // he waits until the close-up is over
                    if (cpuWait <= 0f) StartRunUp(cpuPower);
                }
                if (KeeperIsHuman) UpdateKeeperControl(mouse, kb, pressed);
                break;

            case State.Charging:
                chargeClock += Time.deltaTime;
                power = Mathf.PingPong(chargeClock / (ChargeTime * (relaxed ? 1.6f : 1f)), 1f);   // relaxed mode: slower power bar
                UpdatePowerBar();
                HandleCurveInput(mouse, kb);
                KeepReticleOnTarget();
                if (KeeperIsHuman) UpdateKeeperControl(mouse, kb, false);
                if (ptrSource == PtrTouch) UpdateAim(mouse);                  // on a phone you can still slide your finger to aim
                if (ptrUp || (!ptrHeld && !ptrHeldBlocked))
                {
                    shotChip = chargeClock < ChipTapTime;                     // quick tap = panenka
                    shotPowerful = !shotChip && PowerHeld();                  // right click / RB / POWER button = power shot
                    touchPowerArmed = false;
                    StartRunUp(shotChip ? SweetSpot : power);
                }
                break;

            case State.RunUp:
                if (KeeperIsHuman) UpdateKeeperControl(mouse, kb, pressed);
                UpdateRunUp();
                break;

            case State.Flying:
                if (KeeperIsHuman) UpdateKeeperControl(mouse, kb, pressed);
                UpdateFlight();
                break;

            case State.Result:
                resultTimer -= Time.deltaTime;
                UpdateKeeperReaction();
                if (pressed && resultTotal - resultTimer > 1.0f) resultTimer = 0f;   // click to skip
                if (resultTimer <= 0f)
                {
                    if (replayPending) StartReplay();
                    else NextKick();
                }
                break;

            case State.Replay:
                UpdateReplay(pressed);
                break;

            case State.Finished:
                UpdateEndScreen(mouse, pressed);
                break;
        }
    }

    // mouse wheel (or the curve keys in 1 player mode) bend the shot
    void HandleCurveInput(Mouse mouse, Keyboard kb)
    {
        float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
        Gamepad sp = ShooterPad();
        if (sp != null)
        {
            if (sp.leftShoulder.wasPressedThisFrame) curve = Mathf.Clamp(curve - 0.25f, -1f, 1f);
            if (sp.rightShoulder.wasPressedThisFrame) curve = Mathf.Clamp(curve + 0.25f, -1f, 1f);
            float rx = sp.rightStick.ReadValue().x;
            if (Mathf.Abs(rx) > 0.3f) curve = Mathf.Clamp(curve + rx * Time.deltaTime * 1.6f, -1f, 1f);
        }
        if (Mathf.Abs(wheel) > 0.01f) curve = Mathf.Clamp(curve + Mathf.Sign(wheel) * 0.2f, -1f, 1f);
        if (!twoPlayer)   // in 2 player mode the keyboard belongs to the goalkeeper
        {
            float d = (Held(kb, Act.CurveRight) ? 1f : 0f) - (Held(kb, Act.CurveLeft) ? 1f : 0f);
            if (d != 0f) curve = Mathf.Clamp(curve + d * Time.deltaTime * 1.6f, -1f, 1f);
        }
    }

    // ------------------------------------------------------------------
    // HUMAN GOALKEEPER: keys move him along the line and dive; in 1 player mode the mouse can dive too
    // ------------------------------------------------------------------
    const float KeeperShuffleSpeed = 3.2f;
    const float KeeperShuffleMax = 2.4f;

    void UpdateKeeperControl(Mouse mouse, Keyboard kb, bool pressed)
    {
        if (userDived) return;
        // keeper must stay on his line until the run-up starts: no early guessing
        bool diveAllowed = state == State.RunUp || state == State.Flying;
        if (!diveAllowed)
        {
            if (Pressed(kb, Act.KeeperJump)) { StartTaunt(); return; }   // jump before the kick = put the shooter off
            bool tried = Pressed(kb, Act.KeeperDive) || (pressed && !twoPlayer);
            if (tried && hud != null) hud.ShowCaption("KEEPER, STAY ON YOUR LINE UNTIL THE RUN-UP!");
            if (tried) pressed = false;
        }
        bool mouseKeeper = !twoPlayer;   // in 2 player mode the mouse belongs to the shooter
        float mv = (Held(kb, Act.KeeperRight) ? 1f : 0f) - (Held(kb, Act.KeeperLeft) ? 1f : 0f);
        keeperShuffleX = Mathf.Clamp(keeperShuffleX + mv * KeeperShuffleSpeed * Time.deltaTime, -KeeperShuffleMax, KeeperShuffleMax);

        if (mouseKeeper)
        {
            Vector3 shooterAim = aimPoint;   // keep the CPU's real aim hidden
            UpdateAim(mouse);
            diveTarget = aimPoint;
            aimPoint = shooterAim;
            if (pressed) { DiveAt(diveTarget); return; }
        }
        if (!diveAllowed) return;

        bool up = Held(kb, Act.KeeperJump);
        if (Pressed(kb, Act.KeeperJump) && mv == 0f)
        {
            DiveAt(new Vector3(keeperShuffleX, 2.1f, 0f));
            return;
        }
        if (Pressed(kb, Act.KeeperDive))
        {
            if (mv != 0f) DiveAt(new Vector3(keeperShuffleX + mv * 2.6f, up ? 1.9f : 0.9f, 0f));
            else if (up || !mouseKeeper) DiveAt(new Vector3(keeperShuffleX, 2.1f, 0f));
            else DiveAt(diveTarget);
        }
    }

    void DiveAt(Vector3 t)
    {
        userDived = true;
        keeperTarget = new Vector3(Mathf.Clamp(t.x, -3.4f, 3.4f), Mathf.Clamp(t.y, 0.3f, 2.3f), 0f);
        keeperDelay = 0.05f;
        keeperClock = 0f;
        keeperStartX = keeperShuffleX;
        keeperDiveStarted = false;
        if (!ShooterIsHuman)
        {
            reticle.enabled = false;
            hintText.text = "";
        }
    }

    // ------------------------------------------------------------------
    // MENU / MATCH FLOW
    // ------------------------------------------------------------------
    static readonly Color SevenColor = new Color(1f, 0.45f, 0.42f);
    static readonly Color TenColor = new Color(0.55f, 0.82f, 1f);

    void LoadSettings()
    {
        difficulty = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Difficulty", 1), 0, DifficultyLabel.Length - 1);
        shotIdx = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.ShotIdx", 1), 0, ShotOptions.Length - 1);
        volumeIdx = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.VolumeIdx", 1), 0, VolumeLevels.Length - 1);
        humanNumber = PlayerPrefs.GetInt("SpotKick.Number", 7) == 10 ? 10 : 7;
        gameMode = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Mode", 0), 0, ModeLabel.Length - 1);
        cupIndex = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Cup", 0), 0, 2);
        playerName = PlayerPrefs.GetString("SpotKick.PlayerName", "PLAYER");
        cpuName = PlayerPrefs.GetString("SpotKick.CpuName", "CPU");
        p2Name = PlayerPrefs.GetString("SpotKick.P2Name", "PLAYER 2");
        shotsPerSide = ShotOptions[shotIdx];
        AudioListener.volume = VolumeLevels[volumeIdx];
        int qCount = QualitySettings.names.Length;
        qualityIdx = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Quality", Mathf.Max(0, qCount - 1)), 0, Mathf.Max(0, qCount - 1));   // High by default
        if (qCount > 0 && qualityIdx != QualitySettings.GetQualityLevel()) QualitySettings.SetQualityLevel(qualityIdx, true);
        aimSensitivity = PlayerPrefs.GetFloat("SpotKick.AimSens", 1f);
        invertY = PlayerPrefs.GetInt("SpotKick.InvertY", 0) == 1;
        showHints = PlayerPrefs.GetInt("SpotKick.Hints", 1) == 1;
        colorBlind = PlayerPrefs.GetInt("SpotKick.ColorBlind", 0) == 1;
        relaxed = PlayerPrefs.GetInt("SpotKick.Relaxed", 0) == 1;
        rumbleOn = PlayerPrefs.GetInt("SpotKick.Rumble", 1) == 1;
        hairIdx = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Hair", 0), 0, HairName.Length - 1);
        skinIdx = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.Skin", 0), 0, skinNames != null ? skinNames.Length : 0);
        Hud.ColorBlind = colorBlind;
        LoadBindings();
        LoadDiveHist();
    }

    void SaveSettings()
    {
        PlayerPrefs.SetInt("SpotKick.Difficulty", difficulty);
        PlayerPrefs.SetInt("SpotKick.ShotIdx", shotIdx);
        PlayerPrefs.SetInt("SpotKick.VolumeIdx", volumeIdx);
        PlayerPrefs.SetInt("SpotKick.Number", humanNumber);
        PlayerPrefs.SetInt("SpotKick.Mode", gameMode);
        PlayerPrefs.SetInt("SpotKick.Cup", cupIndex);
        PlayerPrefs.SetInt("SpotKick.Quality", qualityIdx);
        PlayerPrefs.SetString("SpotKick.PlayerName", playerName);
        PlayerPrefs.SetString("SpotKick.CpuName", cpuName);
        PlayerPrefs.SetString("SpotKick.P2Name", p2Name);
        PlayerPrefs.SetFloat("SpotKick.AimSens", aimSensitivity);
        PlayerPrefs.SetInt("SpotKick.InvertY", invertY ? 1 : 0);
        PlayerPrefs.SetInt("SpotKick.Hints", showHints ? 1 : 0);
        PlayerPrefs.SetInt("SpotKick.ColorBlind", colorBlind ? 1 : 0);
        PlayerPrefs.SetInt("SpotKick.Relaxed", relaxed ? 1 : 0);
        PlayerPrefs.SetInt("SpotKick.Rumble", rumbleOn ? 1 : 0);
        PlayerPrefs.SetInt("SpotKick.Hair", hairIdx);
        PlayerPrefs.SetInt("SpotKick.Skin", skinIdx);
        PlayerPrefs.Save();
    }

    string VolumeText() { return "VOLUME    <  " + Mathf.RoundToInt(VolumeLevels[volumeIdx] * 100f) + "%  >"; }

    void RefreshMenuLabels()
    {
        if (hud == null) return;
        int qLevels = QualitySettings.names.Length;
        string qName = qLevels <= 1 ? "HIGH" : qLevels == 2 ? (qualityIdx == 0 ? "LOW" : "HIGH") : (qualityIdx >= qLevels - 1 ? "HIGH" : qualityIdx == 0 ? "LOW" : "MEDIUM");
        hud.SetLabel(Hud.ScreenSettings, 0, VolumeText());
        hud.SetLabel(Hud.ScreenSettings, 1, "GRAPHICS QUALITY    <  " + qName + "  >");
        hud.SetLabel(Hud.ScreenSettings, 2, "AIM SENSITIVITY    <  " + Mathf.RoundToInt(aimSensitivity * 100f) + "%  >");
        hud.SetLabel(Hud.ScreenSettings, 3, "INVERT AIM UP/DOWN    <  " + (invertY ? "ON" : "OFF") + "  >");
        hud.SetLabel(Hud.ScreenSettings, 4, "ON-SCREEN HINTS    <  " + (showHints ? "ON" : "OFF") + "  >");
        hud.SetLabel(Hud.ScreenSettings, 5, "COLOUR-BLIND MODE    <  " + (colorBlind ? "ON" : "OFF") + "  >");
        hud.SetLabel(Hud.ScreenSettings, 6, "RELAXED MODE (SLOWER)    <  " + (relaxed ? "ON" : "OFF") + "  >");
        hud.SetLabel(Hud.ScreenSettings, 7, "RUMBLE / VIBRATION    <  " + (rumbleOn ? "ON" : "OFF") + "  >");
        hud.SetLabel(Hud.ScreenSettings, 11, resetArmed > 0f ? "SURE? CLICK AGAIN" : "RESET PROGRESS");
        hud.hintsOn = showHints;
        hud.SetLabel(Hud.ScreenPause, 2, VolumeText());
        hud.SetLabel(Hud.ScreenSetup, 0, "MODE:   " + ModeLabel[gameMode] + "     (CHANGE)");
        if (!Progress.CupUnlocked(cupIndex)) cupIndex = 0;
        hud.SetLabel(Hud.ScreenSetup, 1, twoPlayer ? "DIFFICULTY    (VS CPU ONLY)" : tournament ? "<  " + CurCup.name + "  >"
                     : career ? "CLUB:  " + (Progress.CareerStarted() ? Progress.CurrentClub().name : "NEW CAREER") : "DIFFICULTY    <  " + DifficultyLabel[difficulty] + "  >");
        hud.SetLabel(Hud.ScreenSetup, 2, career ? "SHOTS EACH    5  (CAREER)" : freeKicks ? "FREE KICKS    5" : keeperChallenge ? "PENALTIES TO SAVE    10"
                     : "SHOTS EACH    <  " + shotsPerSide + "  >");
        hud.SetLabel(Hud.ScreenPlayers, 4, tournament ? "START CUP" : career ? "TO THE CLUB" : "START MATCH");
        hud.SetLabel(Hud.ScreenPlayers, 6, "HAIR  <  " + HairName[hairIdx] + "  >");
        hud.SetLabel(Hud.ScreenPlayers, 7, "LOOK  <  " + SkinLabel(skinIdx) + "  >");
        hud.SetCards(humanNumber, gameMode);
        RefreshBindings();
    }

    Color HumanColor() { return humanNumber == 7 ? SevenColor : TenColor; }
    Color CpuColor() { return humanNumber == 7 ? TenColor : SevenColor; }

    void GoMenu(int screen)
    {
        paused = false;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta;
        slowMoClock = 0f;
        shakeAmp = 0f;
        AudioListener.pause = false;
        rebindAct = -1;
        recording = false;
        replayPending = false;
        matchRunning = false;
        if (tutorialActive) { tutorialActive = false; shotsPerSide = ShotOptions[shotIdx]; gameMode = tutPrevMode; }
        if (hud != null) hud.SetTutorial(null, null);
        state = State.Menu;
        humanKicking = true;
        SetKicker(true);
        ResetBall();
        state = State.Menu;
        reticle.enabled = false;
        messageText.text = "";
        hintText.text = "";
        Cursor.visible = true;
        if (hud != null) { hud.SetPlayVisible(false); hud.replay = false; }
        if (Stadium.Instance != null) Stadium.Instance.UseDaySky();   // the menus always get the sunny sky
        ShowMenuScreen(screen);
    }

    void ShowMenuScreen(int screen)
    {
        // a scene built by an older version of the builder may not have the newer screens yet: never show "nothing"
        if (hud != null && screen >= 0 && !hud.HasScreen(screen))
        {
            Debug.LogWarning("TopBins: menu screen " + screen + " is missing - run SpotKick > Build Game Scene > Rebuild.");
            screen = screen == Hud.ScreenModes ? Hud.ScreenSetup : Hud.ScreenMain;
        }
        menuScreen = screen;
        PlaySound(swishSound, 0.25f);   // soft swish as the menu changes
        nameFocus = -1;
        rebindAct = -1;
        if (hud == null) return;
        if (screen == Hud.ScreenStats) RefreshStats();      // before ShowScreen so the numbers count up
        if (screen == Hud.ScreenLocker) RefreshLocker();
        if (screen == Hud.ScreenMain) RefreshDaily();
        hud.ShowScreen(screen);
        if (screen == Hud.ScreenCareer) RefreshCareer();
        if (screen == Hud.ScreenAchievements) RefreshAchievements();
        if (screen == Hud.ScreenGuide) RefreshGuide();
        RefreshMenuLabels();
        hud.SetFields(playerName, OppName, -1);
    }

    void UpdateMenu(Mouse mouse, Keyboard kb, bool pressed)
    {
        if (hud == null) return;

        // waiting for a new key on the Controls screen
        if (menuScreen == Hud.ScreenControls && rebindAct >= 0)
        {
            hud.Poll(ptrPos, false);
            if (kb != null)
            {
                foreach (KeyControl kc in kb.allKeys)
                {
                    if (kc == null || !kc.wasPressedThisFrame) continue;
                    Key key = kc.keyCode;
                    if (key == Key.Escape) { }
                    else if (key == Key.Delete) { if (rebindSlot == 1) binds[rebindAct, 1] = Key.None; }
                    else binds[rebindAct, rebindSlot] = key;
                    rebindAct = -1;
                    SaveBindings();
                    RefreshBindings();
                    return;
                }
            }
            if (pressed) { rebindAct = -1; RefreshBindings(); }
            return;
        }

        bool padBack = Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;
        if ((kb != null && kb.escapeKey.wasPressedThisFrame) || padBack)
        {
            if (nameFocus >= 0) nameFocus = -1;
            else if (menuScreen == Hud.ScreenControls) ShowMenuScreen(Hud.ScreenSettings);
            else if (menuScreen == Hud.ScreenPlayers) ShowMenuScreen(dailyActive ? Hud.ScreenMain : career ? Hud.ScreenModes : Hud.ScreenSetup);
            else if (menuScreen == Hud.ScreenSetup) ShowMenuScreen(Hud.ScreenModes);
            else if (menuScreen == Hud.ScreenAchievements) ShowMenuScreen(Hud.ScreenStats);
            else if (menuScreen == Hud.ScreenGuide) ShowMenuScreen(Hud.ScreenSettings);
            else if (menuScreen == Hud.ScreenCareer) ShowMenuScreen(Hud.ScreenPlayers);
            else if (menuScreen != Hud.ScreenMain) ShowMenuScreen(Hud.ScreenMain);
            return;
        }
        int hit = hud.Poll(ptrPos, pressed);
        HoverTick();
        if (menuScreen == Hud.ScreenPlayers)
        {
            if (pressed) nameFocus = (hit == 2 || (hit == 3 && !tournament && !career)) ? hit - 2 : -1;
            hud.SetFields(playerName, OppName, nameFocus);
        }
        if (hit < 0) return;
        int dir = hud.lastClick01 < 0.5f ? -1 : 1;
        switch (menuScreen)
        {
            case Hud.ScreenMain:
                Click();
                if (hit == 0 && PlayerPrefs.GetInt("TB.TutorialDone", 0) == 0) { dailyActive = false; StartTutorial(true); }
                else if (hit == 0) { dailyActive = false; shotsPerSide = ShotOptions[shotIdx]; ShowMenuScreen(Hud.ScreenModes); }
                else if (hit == 1)
                {
                    // daily challenge: fixed settings, pick your player and go
                    daily = Progress.Today();
                    dailyActive = true;
                    gameMode = 0;
                    ShowMenuScreen(Hud.ScreenPlayers);
                }
                else if (hit == 2) ShowMenuScreen(Hud.ScreenLocker);
                else if (hit == 3) ShowMenuScreen(Hud.ScreenStats);
                else if (hit == 4) ShowMenuScreen(Hud.ScreenSettings);
                else if (hit == 5) QuitGame();
                return;

            case Hud.ScreenStats:
                if (hit == 0) { Click(); ShowMenuScreen(Hud.ScreenMain); }
                else if (hit == 1) { Click(); ShowMenuScreen(Hud.ScreenAchievements); }
                return;

            case Hud.ScreenAchievements:
                if (hit == 0) { Click(); ShowMenuScreen(Hud.ScreenStats); }
                return;

            case Hud.ScreenModes:
                Click();
                if (hit >= 0 && hit <= 5)
                {
                    gameMode = hit;
                    tourRound = 0;
                    SaveSettings();
                    // career has no options to set (club and shots are fixed): straight to your player
                    ShowMenuScreen(career ? Hud.ScreenPlayers : Hud.ScreenSetup);
                }
                else if (hit == 6) ShowMenuScreen(Hud.ScreenMain);
                return;

            case Hud.ScreenLocker:
                if (hit >= 0 && hit < Progress.Items.Length)
                {
                    Progress.Item it = Progress.Items[hit];
                    if (it.unlocked() && (it.kind == Progress.Kind.Ball || it.kind == Progress.Kind.Kit))
                    {
                        Progress.Equip(it.kind, it.index);
                        ApplyBall();
                        ApplyKits();
                    }
                    Click();
                    RefreshLocker();
                }
                else if (hit == Progress.Items.Length) { Click(); ShowMenuScreen(Hud.ScreenMain); }
                return;

            case Hud.ScreenSetup:          // match options
                if (hit == 0) { Click(); ShowMenuScreen(Hud.ScreenModes); return; }   // the mode row takes you back to the mode cards
                else if (hit == 1)
                {
                    if (gameMode == 0 || freeKicks || keeperChallenge) difficulty = (difficulty + dir + 3) % 3;
                    else if (tournament)
                    {
                        // only cups you have unlocked
                        for (int tries = 0; tries < Progress.Cups.Length; tries++)
                        {
                            cupIndex = (cupIndex + dir + Progress.Cups.Length) % Progress.Cups.Length;
                            if (Progress.CupUnlocked(cupIndex)) break;
                        }
                        tourRound = 0;
                    }
                }
                else if (hit == 2 && !career && !freeKicks && !keeperChallenge) { shotIdx = (shotIdx + dir + ShotOptions.Length) % ShotOptions.Length; shotsPerSide = ShotOptions[shotIdx]; }
                else if (hit == 3) { SaveSettings(); Click(); ShowMenuScreen(Hud.ScreenPlayers); return; }
                else if (hit == 4) { SaveSettings(); Click(); ShowMenuScreen(Hud.ScreenModes); return; }
                SaveSettings();
                RefreshMenuLabels();
                Click();
                return;

            case Hud.ScreenPlayers:        // shirt + names
                if (hit == 0) { humanNumber = 7; ApplySkin(); ApplyLook(); }
                else if (hit == 1) { humanNumber = 10; ApplySkin(); ApplyLook(); }
                else if (hit == 6) { hairIdx = (hairIdx + dir + HairName.Length) % HairName.Length; ApplyLook(); }
                else if (hit == 7)
                {
                    int n = (skinNames != null ? skinNames.Length : 0) + 1;
                    skinIdx = (skinIdx + dir + n) % n;
                    ApplySkin();
                    ApplyLook();
                }
                else if (hit == 4 && career) { SaveSettings(); Click(); OpenCareer(); return; }
                else if (hit == 4) { if (tournament) tourRound = 0; StartMatch(); return; }
                else if (hit == 5) { SaveSettings(); Click(); ShowMenuScreen(dailyActive ? Hud.ScreenMain : career ? Hud.ScreenModes : Hud.ScreenSetup); return; }
                else return;   // name boxes
                SaveSettings();
                RefreshMenuLabels();
                Click();
                return;

            case Hud.ScreenCareer:
                Click();
                if (hit == 0) StartMatch();
                else if (hit == 1 || hit == 2)
                {
                    bool accept = hit == 1;
                    string from = Progress.CurrentClub().name;
                    Progress.AnswerOffer(accept);
                    if (accept && Progress.CareerClub() == Progress.Clubs.Length - 1) Achieve("Euro");
                    RefreshCareer();
                    if (accept) hud.ShowBonus("SIGNED!", Progress.CurrentClub().color);
                    else Commentate("LOYALTY! " + playerName + " STAYS AT " + from + ".", null);
                }
                else if (hit == 3) { Progress.NewCareer(); RefreshCareer(); hud.ShowBonus("NEW CAREER", new Color(1f, 0.85f, 0.3f)); }
                else if (hit == 4) ShowMenuScreen(Hud.ScreenPlayers);
                return;

            case Hud.ScreenGuide:
                Click();
                if (hit >= 0 && hit <= 6) { guidePage = hit; RefreshGuide(); }
                else if (hit == 7) StartTutorial(false);
                else if (hit == 8) ShowMenuScreen(Hud.ScreenSettings);
                return;

            case Hud.ScreenSettings:
                if (hit == 0) { volumeIdx = (volumeIdx + dir + VolumeLevels.Length) % VolumeLevels.Length; AudioListener.volume = VolumeLevels[volumeIdx]; }
                else if (hit == 1)
                {
                    int n = QualitySettings.names.Length;
                    if (n > 0) { qualityIdx = (qualityIdx + dir + n) % n; QualitySettings.SetQualityLevel(qualityIdx, true); }
                }
                else if (hit == 2)
                {
                    int si = System.Array.IndexOf(SensLevels, aimSensitivity);
                    if (si < 0) si = 2;
                    aimSensitivity = SensLevels[(si + dir + SensLevels.Length) % SensLevels.Length];
                }
                else if (hit == 3) invertY = !invertY;
                else if (hit == 4) showHints = !showHints;
                else if (hit == 5) { colorBlind = !colorBlind; Hud.ColorBlind = colorBlind; }
                else if (hit == 6) relaxed = !relaxed;
                else if (hit == 7) { rumbleOn = !rumbleOn; if (rumbleOn) { Rumble(Gamepad.current, 0.4f, 0.6f, 0.2f); Vibrate(60); } }
                else if (hit == 8) { ShowMenuScreen(Hud.ScreenControls); return; }
                else if (hit == 9) { SaveSettings(); Click(); guidePage = 0; ShowMenuScreen(Hud.ScreenGuide); return; }
                else if (hit == 10) { SaveSettings(); ShowMenuScreen(Hud.ScreenMain); return; }
                else if (hit == 11)
                {
                    // two clicks within 3 seconds, so nobody wipes their career by accident
                    if (resetArmed > 0f) { ResetProgress(); resetArmed = 0f; }
                    else resetArmed = 3f;
                }
                SaveSettings();
                RefreshMenuLabels();
                Click();
                return;

            case Hud.ScreenControls:
                if (hit < ActCount)
                {
                    rebindAct = hit;
                    rebindSlot = hud.lastClick01 < 0.7f ? 0 : 1;
                    RefreshBindings();
                }
                else if (hit == 7) { ResetBindings(); RefreshBindings(); Click(); }
                else if (hit == 8) ShowMenuScreen(Hud.ScreenSettings);
                return;
        }
    }

    void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // typing in the name boxes
    void OnTextInput(char c)
    {
        if (state != State.Menu || menuScreen != Hud.ScreenPlayers || nameFocus < 0) return;
        string cur = nameFocus == 0 ? playerName : OppName;
        if (c == '\b') { if (cur.Length > 0) cur = cur.Substring(0, cur.Length - 1); }
        else if (c == '\n' || c == '\r') { nameFocus = -1; return; }
        else if (cur.Length < 12 && (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.'))
            cur += char.ToUpperInvariant(c);
        if (nameFocus == 0) playerName = cur;
        else if (tournament) return;
        else if (twoPlayer) p2Name = cur;
        else cpuName = cur;
    }

    // ---- pause ----
    void Pause()
    {
        InputSystem.ResetHaptics();
        paused = true;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        Cursor.visible = true;
        if (state == State.Charging) { state = State.Aiming; power = 0f; }
        if (hud != null)
        {
            hud.SetPlayVisible(false);
            hud.SetPauseScore(playerName + "   " + score[0] + "  -  " + score[1] + "   " + OppName);
            hud.SetLabel(Hud.ScreenPause, 2, VolumeText());
            hud.ShowScreen(Hud.ScreenPause);
        }
    }

    void Resume()
    {
        paused = false;
        Time.timeScale = 1f;
        Time.fixedDeltaTime = baseFixedDelta;
        slowMoClock = 0f;
        AudioListener.pause = false;
        Cursor.visible = false;
        if (hud != null)
        {
            hud.ShowScreen(-1);
            hud.SetPlayVisible(true);
        }
    }

    void UpdatePause(Mouse mouse, Keyboard kb, bool pressed)
    {
        if (hud == null) return;
        bool padBack = Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame;
        if ((kb != null && kb.escapeKey.wasPressedThisFrame) || Pressed(kb, Act.Pause) || padBack) { Resume(); return; }
        int hit = hud.Poll(ptrPos, pressed);
        HoverTick();
        if (hit < 0) return;
        int dir = hud.lastClick01 < 0.5f ? -1 : 1;
        switch (hit)
        {
            case 0: Resume(); break;
            case 1: Resume(); if (tutorialActive) StartTutorial(tutorialThenMatch); else StartMatch(); break;
            case 2:
                volumeIdx = (volumeIdx + dir + VolumeLevels.Length) % VolumeLevels.Length;
                AudioListener.volume = VolumeLevels[volumeIdx];
                SaveSettings();
                RefreshMenuLabels();
                break;
            case 3: GoMenu(Hud.ScreenMain); break;
        }
    }

    void UpdateEndScreen(Mouse mouse, bool pressed)
    {
        if (hud == null) return;
        int hit = hud.Poll(ptrPos, pressed);
        HoverTick();
        if (hit >= 0) Click();
        if (hud.Current == Hud.ScreenTrophy)
        {
            if (hit == 0) GoMenu(Hud.ScreenMain);
            else if (hit == 1) { tourRound = 0; StartMatch(); }
            return;
        }
        if (hit == 0 && career) GoMenu(Hud.ScreenCareer);
        else if (hit == 0)
        {
            if (tournament) tourRound = humanWon ? tourRound + 1 : 0;   // next round, or start the cup again
            StartMatch();
        }
        else if (hit == 1) GoMenu(Hud.ScreenPlayers);
        else if (hit == 2) GoMenu(Hud.ScreenMain);
    }

    void StartMatch()
    {
        StopMenuReel(false);
        playerName = playerName.Trim();
        cpuName = cpuName.Trim();
        p2Name = p2Name.Trim();
        if (playerName.Length == 0) playerName = "PLAYER";
        if (cpuName.Length == 0) cpuName = "CPU";
        if (p2Name.Length == 0) p2Name = "PLAYER 2";
        SaveSettings();
        tutorialActive = false;
        if (hud != null) hud.SetTutorial(null, null);
        kicks = 0;
        goals = 0;
        shots[0] = shots[1] = 0;
        score[0] = score[1] = 0;
        results[0].Clear();
        results[1].Clear();
        humanKicking = true;
        userDived = false;
        suddenAnnounced = false;
        recording = false;
        replayPending = false;
        if (hud != null) hud.replay = false;
        Progress.ResetMatch();
        if (dailyActive) { gameMode = 0; shotsPerSide = daily.shots; }
        if (career) { if (!Progress.CareerStarted()) Progress.NewCareer(); shotsPerSide = 5; }
        if (freeKicks) shotsPerSide = 5;
        if (keeperChallenge) shotsPerSide = 10;
        matchRunning = true;
        // your club's fans: clap chant and their name on the LED boards (career only)
        if (chant != null)
        {
            AudioClip want = career && clapChantSound != null ? clapChantSound : chantSound;
            if (want != null && chant.clip != want) { chant.clip = want; chant.Play(); }
        }
        if (Stadium.Instance != null) Stadium.Instance.SetClubTexts(career ? Progress.CurrentClub().name : null);
        // CPU keeper personality: fixed per cup opponent, random otherwise
        keeperStyle = tournament ? CurCup.keepers[Mathf.Clamp(tourRound, 0, 2)] : career ? Progress.CareerKeeper() : (Progress.Keeper)Random.Range(0, 5);
        if (Stadium.Instance != null)
        {
            Stadium.Instance.skyFilter = SkyAllowed;
            Stadium.Instance.RandomSky();   // a fresh sky for every match
        }
        ApplyBall();
        ApplyKits();
        ApplySkin();
        ApplyLook();
        if (Stadium.Instance != null) Stadium.Instance.ClearDivots();
        if (hud != null)
        {
            hud.ShowScreen(-1);
            hud.SetPlayVisible(true);
            string keeperInfo = twoPlayer ? "" : "     KEEPER: " + Progress.KeeperStyleName[(int)keeperStyle];
            if (dailyActive) hud.PlayTitle("DAILY CHALLENGE", daily.text);
            else if (tournament) hud.PlayTitle(RoundName[tourRound], playerName + "  VS  " + OppName + "   (" + DifficultyLabel[Diff] + ")" + keeperInfo);
            else if (career) hud.PlayTitle(Progress.CurrentClub().name, "SEASON " + Progress.CareerSeason() + ", MATCH " + (Progress.CareerMatch() + 1) + "  VS  " + OppName + "   (" + DifficultyLabel[Diff] + ")" + keeperInfo);
            else if (freeKicks) hud.PlayTitle("FREE KICK CHALLENGE", "5 FREE KICKS.  OVER OR ROUND THE WALL!" + keeperInfo);
            else if (keeperChallenge) hud.PlayTitle("KEEPER CHALLENGE", "10 PENALTIES.  HOW MANY CAN YOU SAVE?");
            else hud.PlayTitle("SHOOTOUT", playerName + "  VS  " + OppName + keeperInfo);
            if (career) Commentate("THE " + Progress.CurrentClub().name + " FANS ARE IN FULL VOICE!", null);
            if (!twoPlayer)
            {
                if (!career) Commentate("SCOUTING REPORT: " + Progress.KeeperStyleTip[(int)keeperStyle].ToUpperInvariant(), null);
                int ks = (int)keeperStyle;
                hud.ShowKeeperCard(Progress.KeeperNick[ks], OppName + "  -  " + Progress.KeeperStyleName[ks], Progress.KeeperStyleTip[ks], Progress.KeeperColor[ks]);
            }
        }
        Cursor.visible = false;
        humanKicking = !keeperChallenge;
        SetKicker(humanKicking);
        ResetBall();        // ball on the spot first, so the walk-out knows where the player must end up
        if (freeKicks || keeperChallenge) EndWalkOut();   // the challenges get straight on with it
        else StartWalkOut();
        PlayFinalAnthem();
    }

    void EndMatch()
    {
        state = State.Finished;
        messageText.text = "";
        hintText.text = "";
        reticle.enabled = false;
        Cursor.visible = true;
        PlaySound(whistleSound, 0.8f);
        bool happy = humanWon || twoPlayer;
        if (Stadium.Instance != null)
        {
            if (happy) Stadium.Instance.Cheer(); else Stadium.Instance.Groan();
        }
        if (happy) CrowdSwell(goalCheer, 5f, 0.9f); else CrowdSwell(reactionCheer, 3f, 0.6f);
        if (hud != null)
        {
            string title, sub;
            hud.SetButtonVisible(Hud.ScreenEnd, 1, !tournament && !career);
            hud.SetLabel(Hud.ScreenEnd, 0, "PLAY AGAIN");
            // ---- career, daily challenge, unlocks ----
            string extra = "";
            if (!twoPlayer) Progress.RecordMatch(humanWon);
            if (dailyActive)
            {
                if (Progress.DailyMet(daily, humanWon)) extra = "DAILY CHALLENGE COMPLETE!  STREAK: " + Progress.CompleteDaily();
                else extra = "DAILY CHALLENGE NOT DONE - TRY AGAIN!";
            }
            bool cupWon = tournament && humanWon && tourRound >= 2;
            if (cupWon) Progress.RecordCupWin(cupIndex);
            if (cupWon && cupIndex == 0) Achieve("Sudbury");
            if (cupWon && cupIndex == 2) Achieve("World");
            if (humanWon && !twoPlayer)
            {
                bool perfect = results[0].Count >= 5 && !results[0].Contains(0);
                if (perfect) Achieve("Perfect");
                if (score[1] == 0) Achieve("CleanSheet");
            }
            if (dailyActive && Progress.DailyStreak() >= 3) Achieve("Dedicated");
            List<Progress.Item> fresh = Progress.NewUnlocks();
            if (fresh.Count > 0)
            {
                string names = "";
                foreach (Progress.Item it in fresh) names += (names.Length > 0 ? ", " : "") + it.name;
                extra += (extra.Length > 0 ? "     " : "") + "UNLOCKED: " + names;
            }
            if (fresh.Count == 0 && !twoPlayer)
            {
                string next = Progress.NextUnlockHint();
                if (next != "") extra += (extra.Length > 0 ? "     " : "") + next;
            }
            hud.SetEndExtra(extra);

            if (cupWon)
            {
                // won the final: trophy!
                hud.SetPlayVisible(false);
                string unlockLine = fresh.Count > 0 ? "\n" + extra : "";
                hud.SetTrophy(CurCup.name, playerName + " LIFTS THE " + CurCup.name + "!" + unlockLine, CurCup.trophyTint);
                hud.ShowScreen(Hud.ScreenTrophy);
                Commentate(CurCup.name + " CHAMPIONS! WHAT A RUN!", commWin);
                return;
            }
            if (freeKicks)
            {
                bool best = score[0] > Progress.Get("FKBest");
                if (best) Progress.Set("FKBest", score[0]);
                title = score[0] >= 4 ? "DEAD-BALL SPECIALIST!" : score[0] >= 2 ? "NICE STRIKING!" : "KEEP PRACTISING";
                sub = "YOU SCORED " + score[0] + " OF " + shotsPerSide + " FREE KICKS" + (best ? "  -  NEW BEST!" : "  -  BEST: " + Progress.Get("FKBest"));
                hud.SetLabel(Hud.ScreenEnd, 0, "GO AGAIN");
            }
            else if (keeperChallenge)
            {
                int saves = shots[1] - score[1];
                bool best = saves > Progress.Get("KCBest");
                if (best) Progress.Set("KCBest", saves);
                title = saves >= 6 ? "BRICK WALL!" : saves >= 3 ? "SAFE HANDS!" : "BEATEN TOO OFTEN";
                sub = "YOU SAVED " + saves + " OF " + shotsPerSide + " PENALTIES" + (best ? "  -  NEW BEST!" : "  -  BEST: " + Progress.Get("KCBest"));
                hud.SetLabel(Hud.ScreenEnd, 0, "GO AGAIN");
            }
            else if (career)
            {
                string clubName = Progress.CurrentClub().name;
                string news = Progress.RecordCareerMatch(humanWon);
                if (Progress.CareerOffer() >= 0) Achieve("Transfer");
                title = humanWon ? "VICTORY!" : "DEFEAT";
                sub = clubName + "  -  " + news;
                hud.SetLabel(Hud.ScreenEnd, 0, "CONTINUE CAREER");
            }
            else if (tournament)
            {
                title = humanWon ? RoundName[tourRound] + " WON!" : "KNOCKED OUT";
                sub = humanWon ? "NEXT: " + RoundName[tourRound + 1] + " VS " + CurCup.opponents[tourRound + 1] + "  (" + DifficultyLabel[CurCup.level[tourRound + 1]] + ")"
                               : OppName + " KNOCK YOU OUT IN THE " + RoundName[tourRound];
                hud.SetLabel(Hud.ScreenEnd, 0, humanWon ? "NEXT ROUND" : "TRY AGAIN");
            }
            else if (twoPlayer)
            {
                title = (humanWon ? playerName : p2Name) + " WINS!";
                sub = "WHAT A SHOOTOUT!  SWAP SEATS FOR THE REMATCH?";
            }
            else
            {
                title = humanWon ? "YOU WIN!" : "YOU LOSE";
                sub = humanWon ? "WHAT A SHOOTOUT, " + playerName + "!" : cpuName + " TAKES IT. FANCY A REMATCH?";
            }
            hud.SetPlayVisible(false);
            hud.SetEnd(happy, title, sub, playerName, OppName, score[0], score[1], results[0], results[1], shotsPerSide);
            Commentate(twoPlayer ? (humanWon ? playerName : p2Name) + " WINS THE SHOOTOUT!" : humanWon ? "AND THAT'S IT! " + playerName + " WINS IT!" : OppName + " HOLD THEIR NERVE AND WIN IT!", commWin);
            hud.ShowScreen(Hud.ScreenEnd);
        }
    }

    // Is the shootout over? Best of N each, then sudden death.
    bool MatchDecided(out bool humanWins)
    {
        humanWins = false;
        if (freeKicks) { humanWins = score[0] >= 3; return shots[0] >= shotsPerSide; }
        if (keeperChallenge) { humanWins = shots[1] - score[1] >= 5; return shots[1] >= shotsPerSide; }
        int n = shotsPerSide;
        if (shots[0] <= n && shots[1] <= n)
        {
            int rem0 = n - shots[0], rem1 = n - shots[1];
            if (score[0] > score[1] + rem1) { humanWins = true; return true; }
            if (score[1] > score[0] + rem0) { humanWins = false; return true; }
            return false;
        }
        if (shots[0] == shots[1] && score[0] != score[1])
        {
            humanWins = score[0] > score[1];
            return true;
        }
        return false;
    }

    static void SetColliders(Transform root, bool on)
    {
        if (root == null) return;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) c.enabled = on;
    }

    // Whoever you picked (#7 or #10) shoots on your turns and keeps goal on the other side's turns. The other
    // character does the opposite, so there are only ever two models in the scene.
    void SetKicker(bool human)
    {
        if (rival == null)
        {
            player = playerHuman;
            playerAnim = animHuman;
            return;
        }
        Transform humanT = humanNumber == 7 ? playerHuman : rival;
        Transform cpuT = humanNumber == 7 ? rival : playerHuman;
        Animator humanA = humanNumber == 7 ? animHuman : animRival;
        Animator cpuA = humanNumber == 7 ? animRival : animHuman;
        Transform s = human ? humanT : cpuT;
        Transform k = human ? cpuT : humanT;
        Animator sa = human ? humanA : cpuA;
        Animator ka = human ? cpuA : humanA;

        player = s;
        playerAnim = sa;
        s.gameObject.SetActive(true);
        if (sa != null) sa.speed = 1f;
        if (castMode)
        {
            keeper = k;
            keeperAnim = ka;
            k.gameObject.SetActive(true);
            if (ka != null) ka.speed = 1f;
            SetColliders(s, false);   // only the goalkeeper's body is solid
            SetColliders(k, true);
        }
        else
        {
            k.gameObject.SetActive(false);
        }
    }

    void RefreshHud()
    {
        if (hud == null) return;
        hud.SetNames(playerName, OppName, HumanColor(), CpuColor());
        hud.SetShots(results[0], results[1], shotsPerSide, score[0], score[1], humanKicking);
        if (Stadium.Instance != null)
            Stadium.Instance.SetScoreboard(playerName, OppName, score[0], score[1], Dots(results[0]) + "     " + Dots(results[1]));
    }

    // shot history for the big screen: O = scored, X = missed, - = still to take
    string Dots(List<int> r)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        int n = Mathf.Max(tutorialActive ? 0 : shotsPerSide, r.Count);
        int from = Mathf.Max(0, n - 7);
        for (int i = from; i < n; i++)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(i < r.Count ? (r[i] == 1 ? "O" : "X") : "-");
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------
    // CAREER HUB
    // ------------------------------------------------------------------
    void OpenCareer()
    {
        if (!Progress.CareerStarted()) Progress.NewCareer();
        ShowMenuScreen(Hud.ScreenCareer);
    }

    void RefreshCareer()
    {
        if (hud == null) return;
        Progress.Club c = Progress.CurrentClub();
        int offer = Progress.CareerOffer();
        string info = "SEASON " + Progress.CareerSeason() + "     MATCH " + (Progress.CareerMatch() + 1) + " OF " + Progress.SeasonMatches
                    + "     WINS " + Progress.CareerWins() + "     TITLES " + Progress.CareerTitles();
        string next = "NEXT:  " + playerName + " (#" + humanNumber + ")  VS  " + Progress.CareerOpponent() + "   -   " + DifficultyLabel[c.level]
                    + "   -   KEEPER: " + Progress.KeeperStyleName[(int)Progress.CareerKeeper()];
        string offerText = offer >= 0 ? "TRANSFER OFFER!  " + Progress.Clubs[offer].name + " WANT TO SIGN YOU  (" + DifficultyLabel[Progress.Clubs[offer].level] + ")" : "";
        string[] ladder = new string[Progress.Clubs.Length];
        for (int i = 0; i < ladder.Length; i++)
        {
            Progress.Club k = Progress.Clubs[Progress.Clubs.Length - 1 - i];   // top club first
            ladder[i] = k.name + "   (" + DifficultyLabel[k.level] + ")";
        }
        hud.SetCareer(c.name, c.color, info, next, offerText, ladder, Progress.Clubs.Length - 1 - Progress.CareerClub());
        hud.SetButtonVisible(Hud.ScreenCareer, 0, offer < 0);
        hud.SetButtonVisible(Hud.ScreenCareer, 1, offer >= 0);
        hud.SetButtonVisible(Hud.ScreenCareer, 2, offer >= 0);
    }

    // ------------------------------------------------------------------
    // ACCESSIBILITY: colour-blind colours, relaxed mode, rumble and phone vibration
    // ------------------------------------------------------------------
    bool colorBlind, relaxed, rumbleOn = true;

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")] static extern void TopBinsVibrate(int ms);
#endif

    void Rumble(Gamepad g, float low, float high, float seconds)
    {
        if (!rumbleOn || g == null) return;
        g.SetMotorSpeeds(low, high);
        StartCoroutine(StopRumble(g, seconds));
    }

    System.Collections.IEnumerator StopRumble(Gamepad g, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        if (g != null) g.SetMotorSpeeds(0f, 0f);
    }

    // short buzz on phones (Android browsers; iPhones don't allow it)
    void Vibrate(int ms)
    {
        if (!rumbleOn || ptrSource != PtrTouch) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        TopBinsVibrate(ms);
#elif UNITY_ANDROID || UNITY_IOS
        Handheld.Vibrate();
#endif
    }

    void OnApplicationQuit() { InputSystem.ResetHaptics(); }
    void OnDisable() { InputSystem.ResetHaptics(); }

    // ------------------------------------------------------------------
    // RUN-UP STYLES (TAB / middle click / pad Y / the RUN button on a phone)
    //   STUTTER:   a pause half way - early divers and gamblers go too soon, a little less accurate
    //   QUICK JAB: fast - the keeper has less time to react, but it's harder to place
    //   LONG RUN:  more power and more accurate, but the keeper reads it more easily
    // The CPU kicker also remembers where you dive and can open his body one way and shoot the other.
    // ------------------------------------------------------------------
    const int RunNormal = 0, RunStutter = 1, RunJab = 2, RunLong = 3;
    static readonly string[] RunStyleName = { "NORMAL", "STUTTER", "QUICK JAB", "LONG RUN" };
    int runStyle, humanRunStyle;
    float animTime;
    Vector3 lastFootPos;
    bool footPrevValid, cpuFaked, cpuScouted;
    readonly List<int> diveHist = new List<int>();

    string RunStyleKey()
    {
        if (ptrSource == PtrTouch) return "(RUN button)";
        if (ptrSource == PtrPad) return "(Y)";
        return "(TAB)";
    }

    void HandleRunStyleInput(Mouse mouse, Keyboard kb)
    {
        if (playerAnim == null) return;
        Gamepad sp = ShooterPad();
        bool cycle = (kb != null && kb.tabKey.wasPressedThisFrame) || (mouse != null && mouse.middleButton.wasPressedThisFrame)
                     || (sp != null && sp.buttonNorth.wasPressedThisFrame);
        if (cycle) CycleRunStyle();
    }

    void CycleRunStyle()
    {
        humanRunStyle = (humanRunStyle + 1) % RunStyleName.Length;
        PlayerPrefs.SetInt("SpotKick.RunStyle", humanRunStyle);
        Click();
    }

    void LoadDiveHist()
    {
        diveHist.Clear();
        humanRunStyle = Mathf.Clamp(PlayerPrefs.GetInt("SpotKick.RunStyle", 0), 0, RunStyleName.Length - 1);
        string h = PlayerPrefs.GetString("TB.DiveHist", "");
        foreach (string p in h.Split(','))
        {
            int v;
            if (int.TryParse(p, out v)) diveHist.Add(Mathf.Clamp(v, -1, 1));
        }
    }

    void SaveDiveHist()
    {
        PlayerPrefs.SetString("TB.DiveHist", string.Join(",", diveHist.ConvertAll(x => x.ToString()).ToArray()));
    }

    // ------------------------------------------------------------------
    // ACHIEVEMENTS
    // ------------------------------------------------------------------
    void Achieve(string id)
    {
        if (tutorialActive) return;
        if (!Progress.Unlock(id) || hud == null) return;
        int i = System.Array.IndexOf(Progress.AchId, id);
        hud.ShowAchievement(Progress.AchName[i]);
        PlaySound(clickSound, 0.8f);
    }

    void RefreshAchievements()
    {
        if (hud == null) return;
        for (int i = 0; i < Progress.AchId.Length; i++)
            hud.SetAchievement(i, Progress.AchName[i], Progress.AchDesc[i], Progress.HasAch(i));
        hud.SetAchievementCount(Progress.AchCount(), Progress.AchId.Length);
    }

    // ------------------------------------------------------------------
    // MENU GOAL REEL: your best goal plays behind the main menu (saved between sessions)
    // ------------------------------------------------------------------
    readonly List<ReplayFrame> menuReel = new List<ReplayFrame>();
    bool reelOn, reelLoaded, lastGoalHuman;
    float reelClock;

    void MaybeSaveReel()
    {
        if (!lastGoalHuman || tutorialActive || rec.Count < 10) return;
        int score = (lastTopBins || shotChip) ? 3 : (shotPowerful ? 2 : 1);   // the fancier the goal, the better
        if (score < PlayerPrefs.GetInt("TB.ReelScore", 0) && menuReel.Count > 0) return;
        menuReel.Clear();
        for (int i = 0; i < rec.Count; i += 2) menuReel.Add(rec[i]);
        PlayerPrefs.SetString("TB.Reel", SerializeReel(menuReel));
        PlayerPrefs.SetInt("TB.ReelScore", score);
        PlayerPrefs.Save();
        reelLoaded = true;
    }

    static Quaternion Unit(Quaternion q)
    {
        float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        return m < 0.0001f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
    }

    static string F(float v) { return v.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture); }

    static string SerializeReel(List<ReplayFrame> list)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        foreach (ReplayFrame f in list)
        {
            if (sb.Length > 0) sb.Append(';');
            float[] v =
            {
                f.t, f.bp.x, f.bp.y, f.bp.z, f.br.x, f.br.y, f.br.z, f.br.w,
                f.sp.x, f.sp.y, f.sp.z, f.sr.x, f.sr.y, f.sr.z, f.sr.w,
                f.kp.x, f.kp.y, f.kp.z, f.kr.x, f.kr.y, f.kr.z, f.kr.w, f.sn, f.kn
            };
            for (int i = 0; i < v.Length; i++) { sb.Append(F(v[i])); sb.Append(','); }
            sb.Append(f.sh); sb.Append(','); sb.Append(f.kh);
        }
        return sb.ToString();
    }

    static List<ReplayFrame> ParseReel(string s)
    {
        List<ReplayFrame> list = new List<ReplayFrame>();
        if (string.IsNullOrEmpty(s)) return list;
        System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (string fr in s.Split(';'))
        {
            string[] p = fr.Split(',');
            if (p.Length != 26) continue;
            float[] v = new float[24];
            bool ok = true;
            for (int i = 0; i < 24 && ok; i++) ok = float.TryParse(p[i], System.Globalization.NumberStyles.Float, ci, out v[i]);
            int sh, kh;
            if (!ok || !int.TryParse(p[24], out sh) || !int.TryParse(p[25], out kh)) continue;
            ReplayFrame f = new ReplayFrame();
            f.t = v[0];
            // the saved numbers are rounded, so the rotations must be made unit length again
            f.bp = new Vector3(v[1], v[2], v[3]); f.br = Unit(new Quaternion(v[4], v[5], v[6], v[7]));
            f.sp = new Vector3(v[8], v[9], v[10]); f.sr = Unit(new Quaternion(v[11], v[12], v[13], v[14]));
            f.kp = new Vector3(v[15], v[16], v[17]); f.kr = Unit(new Quaternion(v[18], v[19], v[20], v[21]));
            f.sn = v[22]; f.kn = v[23]; f.sh = sh; f.kh = kh;
            list.Add(f);
        }
        return list;
    }

    void UpdateMenuReel()
    {
        if (!reelLoaded)
        {
            reelLoaded = true;
            menuReel.Clear();
            menuReel.AddRange(ParseReel(PlayerPrefs.GetString("TB.Reel", "")));
        }
        bool want = menuReel.Count > 5 && menuScreen == Hud.ScreenMain && !paused;
        if (!want) { if (reelOn) StopMenuReel(true); return; }
        if (!reelOn)
        {
            reelOn = true;
            rec.Clear();
            rec.AddRange(menuReel);
            reelClock = 0f;
            replayIndex = 0;
            replayCam = Random.Range(0, 3);
            replayCut = true;
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.isKinematic = true;
            if (playerAnim != null) playerAnim.speed = 0f;
            if (keeperAnim != null) keeperAnim.speed = 0f;
        }
        float len = rec[rec.Count - 1].t;
        reelClock += Time.deltaTime * 0.6f;
        if (reelClock > len + 1.5f)
        {
            // loop with a different camera
            reelClock = 0f;
            replayIndex = 0;
            replayCam = (replayCam + 1) % 3;
            replayCut = true;
        }
        ApplyFrame(Mathf.Min(reelClock, len));
    }

    void StopMenuReel(bool resetScene)
    {
        if (!reelOn) return;
        reelOn = false;
        rec.Clear();
        if (playerAnim != null) playerAnim.speed = 1f;
        if (keeperAnim != null) keeperAnim.speed = 1f;
        if (resetScene)
        {
            // ResetBall gets a kick ready (it switches the game to aiming), so put it straight back into the menu
            State was = state;
            ResetBall();
            state = was;
            hintText.text = "";
            messageText.text = "";
            reticle.enabled = false;
            if (hud != null) hud.SetPlayVisible(false);
        }
    }

    // ------------------------------------------------------------------
    // RESET PROGRESS (settings and controls are kept)
    // ------------------------------------------------------------------
    float resetArmed;

    void ResetProgress()
    {
        PlayerPrefs.DeleteAll();
        SaveSettings();          // put the settings back
        SaveBindings();
        PlayerPrefs.SetInt("SpotKick.RunStyle", humanRunStyle);
        PlayerPrefs.Save();
        menuReel.Clear();
        reelLoaded = true;
        if (reelOn) StopMenuReel(true);
        diveHist.Clear();
        Progress.ResetMatch();
        if (Stadium.Instance != null) Stadium.Instance.SetClubTexts(null);
        if (hud != null) hud.ShowBonus("FRESH START!", new Color(1f, 0.85f, 0.3f));
        PlaySound(whooshSound, 0.7f);
        RefreshMenuLabels();
    }

    // ------------------------------------------------------------------
    // PERFORMANCE: FPS overlay (F3, pad View/Select, or a 3-finger tap) and, on phones,
    // automatic quality drops if the frame rate stays low
    // ------------------------------------------------------------------
    bool perfOverlay;
    float perfTimer, perfFrames, perfWorst, perfShown;
    float lowFpsTime;
    int perfLevel;

    void UpdatePerf()
    {
        Keyboard kb = Keyboard.current;
        Gamepad gp = Gamepad.current;
        Touchscreen ts = Touchscreen.current;
        bool toggle = (kb != null && kb.f3Key.wasPressedThisFrame) || (gp != null && gp.selectButton.wasPressedThisFrame);
        if (ts != null)
        {
            int down = 0;
            bool began = false;
            foreach (UnityEngine.InputSystem.Controls.TouchControl t in ts.touches)
            {
                if (t.press.isPressed) down++;
                if (t.press.wasPressedThisFrame) began = true;
            }
            if (down >= 3 && began) toggle = true;
        }
        if (toggle) perfOverlay = !perfOverlay;

        float dt = Time.unscaledDeltaTime;
        perfTimer += dt;
        perfFrames++;
        perfWorst = Mathf.Max(perfWorst, dt);
        if (perfTimer >= 0.5f)
        {
            perfShown = perfFrames / perfTimer;
            if (hud != null)
            {
                string q = QualitySettings.names.Length > 0 ? QualitySettings.names[QualitySettings.GetQualityLevel()] : "";
                hud.SetPerf(perfOverlay ? Mathf.RoundToInt(perfShown) + " FPS   worst " + Mathf.RoundToInt(perfWorst * 1000f) + " ms   "
                    + Screen.width + "x" + Screen.height + "   " + q + (Application.isMobilePlatform ? "   PHONE" : "")
                    + (perfLevel > 0 ? "   LIGHT MODE " + perfLevel : "") : "");
            }
            // phones: if a match keeps running under ~38 fps, step the graphics down (twice at most)
            bool playing = state != State.Menu && state != State.Finished && !paused;
            if (Application.isMobilePlatform && playing && perfLevel < 2)
            {
                lowFpsTime = perfShown < 38f ? lowFpsTime + perfTimer : 0f;
                if (lowFpsTime > 4f)
                {
                    perfLevel++;
                    lowFpsTime = 0f;
                    if (Stadium.Instance != null) Stadium.Instance.ReduceQuality(perfLevel);
                }
            }
            perfTimer = 0f;
            perfFrames = 0f;
            perfWorst = 0f;
        }
    }

    // ------------------------------------------------------------------
    // HOW TO PLAY GUIDE (Settings > How To Play)
    // ------------------------------------------------------------------
    int guidePage;
    const string G = "<color=#FFC738><b>";
    const string GE = "</b></color>";

    void RefreshGuide()
    {
        if (hud == null) return;
        string cl = KeyName(binds[(int)Act.CurveLeft, 0]), cr = KeyName(binds[(int)Act.CurveRight, 0]);
        string kl = KeyName(binds[(int)Act.KeeperLeft, 0]), kr = KeyName(binds[(int)Act.KeeperRight, 0]);
        string kd = KeyName(binds[(int)Act.KeeperDive, 0]), kj = KeyName(binds[(int)Act.KeeperJump, 0]);
        string title, body;
        switch (guidePage)
        {
            case 0:
                title = "GAME MODES";
                body =
                    G + "1 PLAYER" + GE + "  -  You against the CPU. You take a penalty, then go in goal for theirs. Pick the difficulty and 3, 5 or 7 shots each.\n\n" +
                    G + "2 PLAYERS" + GE + "  -  A couch shootout. One player shoots with the mouse (or a pad), the other keeps goal with the keyboard (or a second pad). You swap after every kick.\n\n" +
                    G + "CUP" + GE + "  -  Three knockout rounds against set opponents. Win the Sudbury Cup to unlock the Ontario Cup, then the World Cup.\n\n" +
                    G + "CAREER" + GE + "  -  Start at Sudbury Rovers. Each season is 3 matches; win 2 and a bigger club makes you an offer.\n\n" +
                    G + "FREE KICKS" + GE + "  -  5 free kicks from 17-23 m. Curl it round the wall or lift it over - the wall jumps!\n\n" +
                    G + "KEEPER CHALLENGE" + GE + "  -  You're in goal for 10 CPU penalties. Save 5 to pass.\n\n" +
                    G + "DAILY CHALLENGE" + GE + "  -  On the main menu. One new challenge every day (like \"score 2 Top Bins\"). Do it on consecutive days to build a streak.\n\n" +
                    "A match is best of the shots you picked. Still level? It's " + G + "SUDDEN DEATH" + GE + ": one each until someone misses.";
                break;
            case 1:
                title = "SHOOTING";
                body =
                    G + "AIM" + GE + "  -  Move the mouse (left stick on a pad, or touch the goal on a phone). The ring shows where it's going.\n\n" +
                    G + "POWER" + GE + "  -  Hold LEFT CLICK (A / RT, or hold your finger) and let go when the bar is in the " + G + "GOLD ZONE" + GE + ". Too soft falls short, too hard flies over.\n\n" +
                    G + "CURVE" + GE + "  -  Mouse wheel or " + cl + " / " + cr + " (LB / RB, or the < > buttons) bends the ball.\n\n" +
                    G + "POWER SHOT" + GE + "  -  Hold RIGHT CLICK (X, or the POWER button) as you release: much faster, but wilder.\n\n" +
                    G + "PANENKA" + GE + "  -  Just tap instead of holding: a cheeky chip down the middle. Great against keepers who dive early.\n\n" +
                    G + "RUN-UP" + GE + "  -  TAB (Y, or the RUN button) changes it. STUTTER fools early divers, QUICK JAB gives the keeper less time but is less accurate, LONG RUN has more power and accuracy but is easier to read.\n\n" +
                    G + "TOP BINS" + GE + "  -  Score right up in the top corner for a bonus (and some unlocks).";
                break;
            case 2:
                title = "IN GOAL";
                body =
                    G + "MOVE" + GE + "  -  " + kl + " / " + kr + " (left stick) shuffle you along the line before the kick.\n\n" +
                    G + "DIVE" + GE + "  -  Hold a direction and press " + kd + " (A). " + kj + " (Y) jumps for high shots. In 1 player mode you can also just " + G + "CLICK or TAP" + GE + " where you want to dive.\n\n" +
                    G + "STAY ON YOUR LINE" + GE + "  -  You can only dive once the kicker starts his run-up.\n\n" +
                    G + "MIND GAMES" + GE + "  -  Press " + kj + " (Y) BEFORE the run-up to wave and bounce on your line. It can rattle the kicker into a bad shot.\n\n" +
                    G + "READ THE KICKER" + GE + "  -  Watch which way he opens his body - but good kickers fake it. The CPU also remembers which way you like to dive, so mix it up!";
                break;
            case 3:
                title = "DIFFICULTY";
                body =
                    G + "EASY" + GE + "  -  The keeper mostly guesses and dives slowly. CPU kickers miss more and don't go for the corners. Good for learning.\n\n" +
                    G + "NORMAL" + GE + "  -  Reads some shots. CPU kickers are decent.\n\n" +
                    G + "HARD" + GE + "  -  Reads more than half your shots and reacts fast. CPU kickers bend it and hit the odd rocket.\n\n" +
                    G + "ELITE / LEGEND" + GE + "  -  Cup finals and the top of the career ladder. Corners, curve, power and run-up tricks all matter.\n\n" +
                    G + "NERVES" + GE + "  -  In sudden death or a deciding kick, your aim wobbles a little. Keepers waving their arms make it worse.\n\n" +
                    G + "RELAXED MODE" + GE + " (Settings) slows the power bar and the CPU's shots, for younger players.";
                break;
            case 4:
                title = "KEEPER TYPES";
                body =
                    G + "THE ALL-ROUNDER" + GE + "  -  Reads some, guesses some.\n\n" +
                    G + "QUICKSILVER (EARLY DIVER)" + GE + "  -  Goes before the ball is hit. A Panenka or a stutter run-up beats him.\n\n" +
                    G + "THE WALL (STAYS BIG)" + GE + "  -  Rarely dives far. Aim for the corners.\n\n" +
                    G + "THE CAT (SHOT STOPPER)" + GE + "  -  Reacts late but reads well. Power and a quick jab beat him.\n\n" +
                    G + "THE GAMBLER" + GE + "  -  Always picks a corner, and loves a bluff. The middle is often open.\n\n" +
                    G + "TELLS AND BLUFFS" + GE + "  -  Before your kick a keeper may wave his arms, bounce on his line or edge to one side. Edging can be an honest tell or a bluff - it depends on his type. The keeper card before each match tells you who you're facing.";
                break;
            case 5:
                title = "CUPS & CAREER";
                body =
                    G + "CUPS" + GE + "  -  Quarter-final, semi-final, final. Lose once and you start again. Each opponent has a fixed keeper type, so learn them.\n" +
                    "Sudbury Cup (easy to hard)  >  Ontario Cup  >  World Cup (up to LEGEND).\n\n" +
                    G + "CAREER" + GE + "  -  Your club sets the difficulty and your kit.\n" +
                    "Sudbury Rovers  >  North Bay Athletic  >  Ottawa Capitals  >  Toronto Harbour FC  >  Euro Giants.\n" +
                    "Win 2 of 3 matches in a season to get a transfer offer - sign for them or stay loyal. Win all 3 for a league title.\n\n" +
                    "Your stats, achievements and unlocks count in every mode.";
                break;
            default:
                title = "EXTRAS";
                body =
                    G + "LOCKER ROOM" + GE + "  -  Balls, kits, skies and celebrations you unlock by scoring, winning cups and more. Click one to wear it.\n\n" +
                    G + "CAREER STATS" + GE + "  -  Goals, Top Bins, saves, wins and streaks. " + G + "ACHIEVEMENTS" + GE + " are on the same page (16 to collect).\n\n" +
                    G + "SKIES & NIGHT GAMES" + GE + "  -  Each match picks a sky, from sunny days to night games under the floodlights.\n\n" +
                    G + "CONTROLS" + GE + "  -  Mouse + keyboard, Xbox / PlayStation pads, or touch on a phone. Change keys in Settings > Controls.\n\n" +
                    G + "SETTINGS" + GE + "  -  Aim sensitivity, invert aim, hints, colour-blind mode, relaxed mode, rumble / vibration, and RESET PROGRESS.\n\n" +
                    G + "TIP" + GE + "  -  F3 (or a 3-finger tap on a phone) shows the frame rate.";
                break;
        }
        hud.SetGuidePage(guidePage, title, body);
    }

    // ------------------------------------------------------------------
    // CAMERA LOOK: motion blur on rockets, blurred background on face close-ups, contact shadows
    // ------------------------------------------------------------------
    void UpdateCameraLook()
    {
        Stadium st = Stadium.Instance;
        if (st == null || ball == null) return;
        st.SetMotionBlur(state == State.Flying && shotPowerful ? 0.45f : 0f);
        st.SetCloseUpFocus(state == State.Aiming && faceClock < FaceCamDur);
        st.SetContactShadows(GroundUnder(playerAnim, player), GroundUnder(keeperAnim, keeper), ball.position, true);
    }

    static Vector3 GroundUnder(Animator a, Transform t)
    {
        if (t == null || !t.gameObject.activeInHierarchy) return new Vector3(0f, -100f, 0f);
        Transform hips = (a != null && a.isHuman) ? a.GetBoneTransform(HumanBodyBones.Hips) : null;
        Vector3 p = hips != null ? hips.position : t.position;
        return new Vector3(p.x, 0f, p.z);
    }

    // ------------------------------------------------------------------
    // FREE KICK CHALLENGE: 5 free kicks from 17-23 m with a jumping wall
    // KEEPER CHALLENGE: 10 CPU penalties, you're in goal
    // ------------------------------------------------------------------
    Vector3 spotPos;                 // where the ball sits (penalty spot = origin)
    bool matchRunning, wallHit;
    float baseYaw, wallJumpClock = 99f;
    Transform fkWall;
    float wallBaseY;

    Vector3 SpotDir
    {
        get
        {
            Vector3 d = new Vector3(0f, 0f, GoalZ) - spotPos;
            d.y = 0f;
            return d.sqrMagnitude > 0.01f ? d.normalized : Vector3.forward;
        }
    }

    // the usual camera spot behind the ball, looking at the goal
    Vector3 CamHomeNow { get { return spotPos - SpotDir * 5.5f + Vector3.up * 1.9f; } }

    Vector3 PickFreeKickSpot()
    {
        float z = Random.Range(-12f, -6f);                 // 17-23 m from the goal line
        float x = Random.Range(-6f, 6f);
        if (Mathf.Abs(x) < 1.5f && Random.value < 0.5f) x = 0f;   // some straight ones
        return new Vector3(x, 0f, z);
    }

    // four players 9.15 m away, covering the near-post side
    void PlaceWall(bool show)
    {
        if (!show) { if (fkWall != null) fkWall.gameObject.SetActive(false); return; }
        if (fkWall == null) BuildWall();
        fkWall.gameObject.SetActive(true);
        float side = Mathf.Abs(spotPos.x) > 0.5f ? Mathf.Sign(spotPos.x) : (Random.value < 0.5f ? -1f : 1f);
        Vector3 cover = new Vector3(side * 1.7f, 0f, GoalZ);
        Vector3 dir = cover - spotPos; dir.y = 0f; dir.Normalize();
        Vector3 pos = spotPos + dir * 9.15f;
        fkWall.position = pos;
        fkWall.rotation = Quaternion.LookRotation(-dir);   // facing the ball
        wallBaseY = 0f;
        wallJumpClock = 99f;
    }

    void BuildWall()
    {
        GameObject w = new GameObject("FreeKickWall");
        fkWall = w.transform;
        // copies of the 3D fans in their shirts; simple figures if the fans are missing
        Animator[] src = Fans.Instance != null ? Fans.Instance.fans : null;
        for (int i = 0; i < 4; i++)
        {
            float x = (i - 1.5f) * 0.58f;
            GameObject man;
            if (src != null && src.Length > i && src[i] != null)
            {
                man = Instantiate(src[i].gameObject, fkWall);
                Animator a = man.GetComponent<Animator>();
                if (a != null) { a.Play("Idle", 0, Random.value); a.speed = Random.Range(0.9f, 1.1f); }
            }
            else
            {
                man = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                man.transform.SetParent(fkWall, false);
                man.transform.localScale = new Vector3(0.5f, 0.92f, 0.35f);
                Destroy(man.GetComponent<Collider>());
                man.transform.localPosition = new Vector3(x, 0.92f, 0f);
                continue;
            }
            man.transform.localPosition = new Vector3(x, 0f, 0f);
            man.transform.localRotation = Quaternion.identity;
            foreach (Collider c in man.GetComponentsInChildren<Collider>()) Destroy(c);
        }
        // one box the ball bounces off (moves with the jump)
        BoxCollider bc = w.AddComponent<BoxCollider>();
        bc.center = new Vector3(0f, 0.95f, 0f);
        bc.size = new Vector3(2.35f, 1.9f, 0.45f);
        Rigidbody body = w.AddComponent<Rigidbody>();
        body.isKinematic = true;
        PhysicsMaterial pm = new PhysicsMaterial("Wall");
        pm.bounciness = 0.35f;
        bc.sharedMaterial = pm;
    }

    void UpdateWall()
    {
        if (fkWall == null || !fkWall.gameObject.activeSelf) return;
        if (wallJumpClock < 1f)
        {
            wallJumpClock += Time.deltaTime;
            float j = wallJumpClock < 0.6f ? Mathf.Sin(wallJumpClock / 0.6f * Mathf.PI) * 0.42f : 0f;
            Vector3 p = fkWall.position;
            p.y = wallBaseY + j;
            fkWall.position = p;
        }
    }

    // the cup final and the last match of a career season get an anthem before kick-off
    void PlayFinalAnthem()
    {
        bool final = (tournament && tourRound == 2) || (career && Progress.CareerMatch() == Progress.SeasonMatches - 1);
        if (!final || anthemSound == null) return;
        PlaySound(anthemSound, 0.75f);
        Commentate(tournament ? "THE ANTHEM RINGS OUT. IT'S CUP FINAL DAY!" : "THE LAST MATCH OF THE SEASON. LISTEN TO THIS CROWD!", null);
    }

    // ------------------------------------------------------------------
    // YOUR PLAYER: hair colour and your name on the back of the shirt
    // ------------------------------------------------------------------
    static readonly string[] HairName = { "NATURAL", "BLACK", "BROWN", "BLONDE", "GINGER", "PLATINUM", "BLUE", "PINK" };
    static readonly Color[] HairColor =
    {
        Color.white, new Color(0.06f, 0.05f, 0.05f), new Color(0.3f, 0.18f, 0.1f), new Color(0.85f, 0.7f, 0.38f),
        new Color(0.75f, 0.32f, 0.12f), new Color(0.9f, 0.9f, 0.88f), new Color(0.15f, 0.4f, 0.95f), new Color(1f, 0.4f, 0.75f)
    };
    int hairIdx;
    readonly Dictionary<Renderer, Material[]> hairOriginal = new Dictionary<Renderer, Material[]>();

    Transform HumanCharacter { get { return humanNumber == 7 || rival == null ? playerHuman : rival; } }
    Animator HumanAnimator { get { return humanNumber == 7 || rival == null ? animHuman : animRival; } }

    void ApplyLook()
    {
        // put everyone's hair back first, then colour yours
        foreach (KeyValuePair<Renderer, Material[]> kv in hairOriginal) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
        hairOriginal.Clear();
        Transform me = HumanCharacter;
        if (me == null) return;
        if (hairIdx > 0)
        {
            foreach (Renderer r in me.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].name.ToLower().Contains("hair")) continue;
                    if (!changed) hairOriginal[r] = (Material[])mats.Clone();
                    Material m = new Material(mats[i]);
                    m.SetTexture("_BaseMap", null);   // flat dyed colour
                    m.SetColor("_BaseColor", HairColor[hairIdx]);
                    mats[i] = m;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }
    }

    // ------------------------------------------------------------------
    // PLAYER LOOKS (skins): the extra Mixamo characters sit switched off inside both players;
    // yours shows the one you picked, the opponent always wears the club kit
    // ------------------------------------------------------------------
    int skinIdx;   // 0 = the classic kit

    string SkinLabel(int i)
    {
        if (i <= 0 || skinNames == null || i > skinNames.Length) return "CLASSIC KIT";
        string n = skinNames[i - 1].Replace("Player_", "").Replace("_", " ").ToUpperInvariant();
        if (n == "2") return "STREETWEAR";
        if (n == "GIRL") return "MICHELLE";
        return n;
    }

    void ApplySkin()
    {
        if (playerHuman == null) return;
        int count = skinNames != null ? skinNames.Length : 0;
        if (skinIdx > count) skinIdx = 0;
        Transform mine = HumanCharacter;
        foreach (Transform root in new[] { playerHuman, rival })
        {
            if (root == null) continue;
            string want = (root == mine && skinIdx > 0) ? "Skin_" + skinNames[skinIdx - 1] : "Model";
            if (root.Find(want) == null) want = "Model";
            Animator active = null;
            foreach (Transform c in root)
            {
                if (c.name != "Model" && !c.name.StartsWith("Skin_")) continue;
                bool on = c.name == want;
                if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
                if (on) active = c.GetComponent<Animator>();
            }
            if (active == null) continue;
            if (root == playerHuman) animHuman = active; else animRival = active;
        }
        SetKicker(humanKicking);
        if (playerAnim != null) StartCoroutine(MeasureKickFootLater());   // a new body: measure where the kicking foot is again
    }

    // ------------------------------------------------------------------
    // KEEPER MIND GAMES: before the kick the CPU keeper waves his arms, edges to one side
    // (an honest tell or a bluff, depending on his personality) or bounces on his line.
    // A human keeper can do it too: the JUMP key (pad Y) before the run-up puts the shooter off.
    // ------------------------------------------------------------------
    int keeperTrick;            // 0 none, 1 waves his arms, 2 edges to a side, 3 bounces on the line
    float keeperLean;           // world x side he edges to (-1 / +1)
    bool leanHonest;
    float trickClock, trickWeight, armWeight, keeperBob, distract;
    bool trickAnnounced;
    float tauntClock = 99f, tauntCooldown;
    bool shooterRattled, pendingRattle;

    float PressureNow { get { return Mathf.Max(pressure, distract); } }

    void PlanKeeperTrick()
    {
        keeperTrick = 0;
        keeperLean = 0f;
        trickClock = 0f;
        trickWeight = 0f;
        trickAnnounced = false;
        tauntClock = 99f;
        tauntCooldown = 0f;
        shooterRattled = false;
        pendingRattle = false;
        distract = 0f;
        if (KeeperIsHuman || tutorialActive) return;
        float r = Random.value;
        float honest = 0.6f;
        switch (keeperStyle)
        {
            case Progress.Keeper.Gambler: keeperTrick = r < 0.45f ? 2 : (r < 0.8f ? 1 : 3); honest = 0.3f; break;     // loves a bluff
            case Progress.Keeper.EarlyDiver: keeperTrick = r < 0.55f ? 2 : (r < 0.8f ? 3 : 0); honest = 0.85f; break; // gives it away
            case Progress.Keeper.StaysBig: keeperTrick = r < 0.5f ? 1 : (r < 0.75f ? 3 : 0); break;
            case Progress.Keeper.ShotStopper: keeperTrick = r < 0.35f ? 3 : 0; honest = 0.5f; break;
            default: keeperTrick = r < 0.3f ? 1 : (r < 0.55f ? 2 : (r < 0.7f ? 3 : 0)); break;
        }
        if (Diff == 0 && Random.value < 0.5f) keeperTrick = 0;   // easy keepers mostly behave
        if (keeperTrick == 2)
        {
            keeperLean = Random.value < 0.5f ? -1f : 1f;
            leanHonest = Random.value < honest;
        }
    }

    void StartTaunt()
    {
        if (tauntCooldown > 0f) return;
        tauntClock = 0f;
        tauntCooldown = 2.2f;
        if (ShooterIsHuman) distract = 0.7f;           // 2 players: the shooter's aim starts to drift
        else shooterRattled = true;                    // the CPU might snatch at it
        if (hud != null) hud.ShowCaption(Pick(new[] { "THE KEEPER IS TRYING TO PUT HIM OFF!", "WHAT A SHOW ON THE LINE!", "MIND GAMES FROM THE KEEPER!" }));
    }

    void UpdateKeeperTrick()
    {
        float dt = Time.deltaTime;
        bool preKick = state == State.Aiming || state == State.Charging;
        if (tauntCooldown > 0f) tauntCooldown -= dt;
        distract = Mathf.MoveTowards(distract, 0f, dt * 0.3f);

        // human keeper's taunt: arms up and a couple of hops
        float tauntW = 0f;
        if (tauntClock < 1.4f)
        {
            tauntClock += dt;
            tauntW = Mathf.Clamp01(tauntClock / 0.15f) * Mathf.Clamp01((1.4f - tauntClock) / 0.3f);
        }

        // CPU keeper's trick fades in once the intro camera has settled
        float want = 0f;
        if (preKick && keeperTrick != 0 && introClock >= introDur)
        {
            trickClock += dt;
            want = Mathf.SmoothStep(0f, 1f, (trickClock - 0.3f) / 0.8f);
        }
        if (!preKick && state != State.RunUp) want = 0f;
        trickWeight = Mathf.MoveTowards(trickWeight, want, dt * (state == State.RunUp ? 0.6f : 2f));
        float t = Time.time;

        float bob = 0f, arms = 0f;
        if (!KeeperIsHuman && keeperClock < 0f)
        {
            switch (keeperTrick)
            {
                case 1: arms = trickWeight; distract = Mathf.Max(distract, ShooterIsHuman ? 0.3f * trickWeight : 0f); break;
                case 2: keeperShuffleX = keeperLean * 0.5f * trickWeight; break;
                case 3:
                    bob = Mathf.Abs(Mathf.Sin(t * 5.5f)) * 0.12f * trickWeight;
                    keeperShuffleX = Mathf.Sin(t * 1.7f) * 0.35f * trickWeight;
                    break;
            }
        }
        if (tauntW > 0f)
        {
            arms = Mathf.Max(arms, tauntW);
            bob = Mathf.Max(bob, Mathf.Abs(Mathf.Sin(tauntClock * 9f)) * 0.18f * tauntW);
        }
        keeperBob = bob;
        armWeight = Mathf.MoveTowards(armWeight, arms, dt * 4f);

        // the commentator points it out once
        if (!trickAnnounced && trickWeight > 0.9f && ShooterIsHuman && hud != null)
        {
            trickAnnounced = true;
            if (keeperTrick == 1) hud.ShowCaption("HE'S WAVING HIS ARMS, TRYING TO PUT YOU OFF!");
            else if (keeperTrick == 2) hud.ShowCaption("HE'S EDGING TO YOUR " + (keeperLean > 0f ? "RIGHT" : "LEFT") + "... A TELL OR A BLUFF?");
            else if (keeperTrick == 3) hud.ShowCaption("HE'S BOUNCING ON HIS LINE!");
        }
    }

    // arms up and waving (added on top of the idle animation, after the Animator has run)
    void ApplyKeeperArms()
    {
        if (armWeight < 0.01f || keeperAnim == null || keeperClock >= 0f || !keeperAnim.isHuman) return;
        Transform l = keeperAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        Transform r = keeperAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        Transform la = keeperAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Transform ra = keeperAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        if (l == null || r == null) return;
        Vector3 fwd = keeper.forward;   // he faces the kicker; his left hand is on world +x
        float t = Time.time;
        float a = (55f + 30f * Mathf.Sin(t * 7f)) * armWeight;
        float b = (55f + 30f * Mathf.Sin(t * 7f + 1.6f)) * armWeight;
        l.rotation = Quaternion.AngleAxis(-a, fwd) * l.rotation;
        r.rotation = Quaternion.AngleAxis(b, fwd) * r.rotation;
        if (la != null) la.rotation = Quaternion.AngleAxis(-25f * armWeight * Mathf.Sin(t * 14f), fwd) * la.rotation;
        if (ra != null) ra.rotation = Quaternion.AngleAxis(25f * armWeight * Mathf.Sin(t * 14f), fwd) * ra.rotation;
    }

    // ------------------------------------------------------------------
    // TUTORIAL: about 30 seconds on the first PLAY (or SETTINGS > HOW TO PLAY)
    // aim at a corner, score, bend one, then save one in goal. Nothing counts towards stats.
    // ------------------------------------------------------------------
    static readonly float[] SensLevels = { 0.6f, 0.8f, 1f, 1.25f, 1.5f };
    bool tutorialActive, tutorialThenMatch;
    int tutStep, tutPrevMode;
    float tutHold;

    void StartTutorial(bool thenMatch)
    {
        tutorialThenMatch = thenMatch;
        if (!tutorialActive) tutPrevMode = gameMode;
        gameMode = 0;
        StartMatch();                 // a normal match setup (clears the tutorial flag), then switch it on
        tutorialActive = true;
        tutStep = 0;
        tutHold = 0f;
        shotsPerSide = 99;
        keeperStyle = Progress.Keeper.Gambler;   // a keeper who guesses, so a good shot goes in
        EndWalkOut();                 // no walk-out in the tutorial
        if (hud != null) hud.PlayTitle("HOW TO PLAY", "4 quick steps");
        ShowTutorialStep();
    }

    void ShowTutorialStep()
    {
        if (hud == null) return;
        bool touch = ptrSource == PtrTouch, pad = ptrSource == PtrPad;
        switch (tutStep)
        {
            case 0:
                hud.SetTutorial("1 / 4   AIM",
                    touch ? "Drag your finger to a TOP CORNER of the goal." :
                    pad ? "Move the LEFT STICK to a TOP CORNER of the goal." :
                          "Move the MOUSE to a TOP CORNER of the goal.");
                break;
            case 1:
                hud.SetTutorial("2 / 4   SHOOT",
                    touch ? "HOLD your finger to charge. Let go when the bar is in the GOLD zone." :
                    pad ? "HOLD A (or RT) to charge. Let go when the bar is in the GOLD zone." :
                          "HOLD LEFT CLICK to charge. Let go when the bar is in the GOLD zone.");
                break;
            case 2:
                hud.SetTutorial("3 / 4   CURVE",
                    touch ? "Tap the  <  or  >  buttons to bend the ball, then shoot." :
                    pad ? "Press LB or RB to bend the ball, then shoot." :
                          "Roll the WHEEL (or " + KeyName(binds[(int)Act.CurveLeft, 0]) + " / " + KeyName(binds[(int)Act.CurveRight, 0]) + ") to bend the ball, then shoot.");
                break;
            case 3:
                hud.SetTutorial("4 / 4   SAVE",
                    touch ? "You're in goal! TAP where you think the ball is going." :
                    pad ? "You're in goal! Move the cursor and press A to dive there." :
                          "You're in goal! CLICK where you think the ball is going, or use " + KeeperKeysText() + ".");
                break;
            default:
                hud.SetTutorial("YOU'RE READY!", tutorialThenMatch ? "Now pick your match!" : "Change these any time in SETTINGS.");
                break;
        }
    }

    // called every frame while aiming in the tutorial: may the player shoot yet?
    bool TutorialAllowsShot()
    {
        if (tutStep == 0)
        {
            bool corner = Mathf.Abs(aimPoint.x) > GoalHalfWidth - 1.3f && aimPoint.y > GoalHeight - 0.9f;
            tutHold = corner ? tutHold + Time.deltaTime : 0f;
            if (tutHold > 0.35f) { tutStep = 1; Click(); ShowTutorialStep(); }
            return false;
        }
        if (tutStep == 2) return Mathf.Abs(curve) >= 0.3f;
        return true;
    }

    void TutorialNext()
    {
        tutStep++;
        if (tutStep >= 4)
        {
            PlayerPrefs.SetInt("TB.TutorialDone", 1);
            PlayerPrefs.Save();
            ShowTutorialStep();
            StartCoroutine(FinishTutorialLater());
            return;
        }
        humanKicking = tutStep != 3;
        SetKicker(humanKicking);
        ResetBall();
        ShowTutorialStep();
        if (tutStep == 3 && hud != null) hud.PlayTitle("SAVE IT!", "");
    }

    System.Collections.IEnumerator FinishTutorialLater()
    {
        state = State.Finished;   // nothing moves while the card shows
        reticle.enabled = false;
        yield return new WaitForSeconds(2.2f);
        if (!tutorialActive) yield break;   // they quit to the menu
        tutorialActive = false;
        shotsPerSide = ShotOptions[shotIdx];
        gameMode = tutPrevMode;
        if (hud != null) hud.SetTutorial(null, null);
        if (tutorialThenMatch) { shotsPerSide = ShotOptions[shotIdx]; GoMenu(Hud.ScreenModes); }   // straight on to picking the match
        else GoMenu(Hud.ScreenSettings);
    }

    // ------------------------------------------------------------------
    // INPUT: one pointer for mouse, touch (phone) and gamepad (virtual cursor)
    // ------------------------------------------------------------------
    const int PtrMouse = 0, PtrTouch = 1, PtrPad = 2;
    int ptrSource = PtrMouse;
    Vector2 ptrPos;
    bool ptrDown, ptrHeld, ptrUp, ptrHeldBlocked, touchOnButton, touchPowerArmed;
    Vector2 padCursor = new Vector2(-1f, -1f);
    float lastTouchTime = -99f;
    float aimSensitivity = 1f;
    bool invertY, showHints = true;

    Gamepad PadOf(int player) { var all = Gamepad.all; return player < all.Count ? all[player] : null; }
    // in 2 player mode each player has their own pad (player 1 = first pad); in 1 player mode any pad works
    Gamepad ShooterPad()
    {
        if (!twoPlayer) return Gamepad.current;
        return humanKicking ? PadOf(0) : PadOf(1);
    }
    Gamepad KeeperPad()
    {
        if (!twoPlayer) return Gamepad.current;
        return humanKicking ? PadOf(1) : PadOf(0);
    }
    Gamepad PointerPad()
    {
        bool inMatch = state == State.Aiming || state == State.Charging || state == State.RunUp || state == State.Flying;
        return inMatch ? ShooterPad() : Gamepad.current;
    }

    void UpdatePointer()
    {
        Mouse m = Mouse.current;
        Touchscreen ts = Touchscreen.current;
        Gamepad gp = PointerPad();
        if (padCursor.x < 0f) padCursor = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        // whichever device was used last drives the pointer
        // (phone browsers also fake mouse events from touches, so the mouse only takes over a while after the last touch)
        bool touching = ts != null && (ts.primaryTouch.press.isPressed || ts.primaryTouch.press.wasReleasedThisFrame);
        if (touching) lastTouchTime = Time.unscaledTime;
        bool mouseAllowed = Time.unscaledTime - lastTouchTime > 1.5f;
        if (touching) ptrSource = PtrTouch;
        else if (gp != null && (gp.leftStick.ReadValue().sqrMagnitude > 0.04f || gp.buttonSouth.wasPressedThisFrame || gp.rightTrigger.wasPressedThisFrame
                                || gp.startButton.wasPressedThisFrame || gp.dpad.ReadValue().sqrMagnitude > 0.1f)) ptrSource = PtrPad;
        else if (mouseAllowed && m != null && (m.delta.ReadValue().sqrMagnitude > 0.5f || m.leftButton.wasPressedThisFrame)) ptrSource = PtrMouse;

        switch (ptrSource)
        {
            case PtrTouch:
                if (ts == null) { ptrDown = ptrUp = ptrHeld = false; break; }
                ptrPos = ts.primaryTouch.position.ReadValue();
                ptrDown = ts.primaryTouch.press.wasPressedThisFrame;
                ptrHeld = ts.primaryTouch.press.isPressed;
                ptrUp = ts.primaryTouch.press.wasReleasedThisFrame;
                break;
            case PtrPad:
                if (gp == null) { ptrDown = ptrUp = ptrHeld = false; break; }
                Vector2 stick = gp.leftStick.ReadValue() + gp.dpad.ReadValue();
                if (stick.sqrMagnitude > 1f) stick.Normalize();
                if (invertY && state != State.Menu && !paused) stick.y = -stick.y;
                padCursor += stick * Screen.height * 0.9f * aimSensitivity * Time.unscaledDeltaTime;
                padCursor.x = Mathf.Clamp(padCursor.x, 0f, Screen.width);
                padCursor.y = Mathf.Clamp(padCursor.y, 0f, Screen.height);
                ptrPos = padCursor;
                ptrDown = gp.buttonSouth.wasPressedThisFrame || gp.rightTrigger.wasPressedThisFrame;
                ptrHeld = gp.buttonSouth.isPressed || gp.rightTrigger.isPressed;
                ptrUp = gp.buttonSouth.wasReleasedThisFrame || gp.rightTrigger.wasReleasedThisFrame;
                break;
            default:
                if (m == null) { ptrDown = ptrUp = ptrHeld = false; break; }
                ptrPos = m.position.ReadValue();
                ptrDown = m.leftButton.wasPressedThisFrame;
                ptrHeld = m.leftButton.isPressed;
                ptrUp = m.leftButton.wasReleasedThisFrame;
                padCursor = ptrPos;
                break;
        }
        if (hud != null) hud.SetPadCursor(ptrPos, ptrSource == PtrPad && (state == State.Menu || state == State.Finished || paused));
    }

    bool PowerHeld()
    {
        if (touchPowerArmed) return true;
        Mouse m = Mouse.current;
        if (m != null && m.rightButton.isPressed) return true;
        Gamepad sp = ShooterPad();
        return sp != null && (sp.buttonWest.isPressed || sp.leftTrigger.isPressed);
    }

    // keeper on a gamepad: left stick / d-pad moves, A dives (towards the stick), Y jumps; Start pauses
    bool PadHeld(Act a)
    {
        Gamepad kp = KeeperPad();
        if (kp == null) return false;
        Vector2 st = kp.leftStick.ReadValue() + kp.dpad.ReadValue();
        switch (a)
        {
            case Act.KeeperLeft: return st.x < -0.4f;
            case Act.KeeperRight: return st.x > 0.4f;
            case Act.KeeperJump: return kp.buttonNorth.isPressed || st.y > 0.6f;
            case Act.KeeperDive: return kp.buttonSouth.isPressed;
            default: return false;
        }
    }

    bool PadPressed(Act a)
    {
        Gamepad any = Gamepad.current;
        if (a == Act.Pause) return any != null && any.startButton.wasPressedThisFrame;
        Gamepad kp = KeeperPad();
        if (kp == null) return false;
        switch (a)
        {
            case Act.KeeperJump: return kp.buttonNorth.wasPressedThisFrame;
            case Act.KeeperDive: return kp.buttonSouth.wasPressedThisFrame;
            default: return false;
        }
    }

    // on-screen buttons on a phone: 0 curve left, 1 curve right, 2 power shot, 3 pause
    void OnTouchButton(int b)
    {
        switch (b)
        {
            case 0: curve = Mathf.Clamp(curve - 0.25f, -1f, 1f); break;
            case 1: curve = Mathf.Clamp(curve + 0.25f, -1f, 1f); break;
            case 2: touchPowerArmed = !touchPowerArmed; break;
            case 4: if (state == State.Aiming && ShooterIsHuman) CycleRunStyle(); break;
            case 3:
                bool inMatch = state != State.Menu && state != State.Finished;
                if (paused) Resume(); else if (inMatch) Pause();
                break;
        }
        Click();
    }

    // ------------------------------------------------------------------
    // PHONES: landscape only, lighter graphics, the on-screen keyboard for names
    // ------------------------------------------------------------------
    bool mobileTuned;
    TouchScreenKeyboard phoneKeyboard;
    int kbField = -1;

    CanvasScaler uiScaler;

    void UpdateMobile()
    {
        bool mobile = Application.isMobilePlatform;
        // wide screens (phones are often 2:1) keep the UI's height; narrower ones keep its width, so nothing gets cut off
        if (uiScaler == null && hud != null) uiScaler = hud.GetComponent<CanvasScaler>();
        if (uiScaler != null && Screen.height > 0) uiScaler.matchWidthOrHeight = (float)Screen.width / Screen.height >= 1.77f ? 1f : 0f;
        if (hud != null) hud.SetRotateHint(mobile && Screen.height > Screen.width);
        if (mobile && !mobileTuned)
        {
            mobileTuned = true;
            // phones: no 3D fans, no depth of field, fewer shadows; everything else stays
            if (Fans.Instance != null) Fans.Instance.gameObject.SetActive(false);
            QualitySettings.shadowDistance = 30f;
            if (Stadium.Instance != null) Stadium.Instance.LowPower();
            Application.targetFrameRate = 60;
            if (hintText != null) hintText.fontSize = Mathf.RoundToInt(hintText.fontSize * 1.3f);   // easier to read on a small screen
        }
        // typing names on a phone
        if (state == State.Menu && menuScreen == Hud.ScreenPlayers && nameFocus >= 0 && ptrSource == PtrTouch && TouchScreenKeyboard.isSupported)
        {
            if (phoneKeyboard != null && kbField != nameFocus) { phoneKeyboard.active = false; phoneKeyboard = null; }   // tapped the other box
            if (phoneKeyboard == null)
            {
                kbField = nameFocus;
                phoneKeyboard = TouchScreenKeyboard.Open(nameFocus == 0 ? playerName : OppName, TouchScreenKeyboardType.Default, false, false, false);
            }
            if (phoneKeyboard != null)
            {
                string t = phoneKeyboard.text ?? "";
                t = t.ToUpperInvariant();
                if (t.Length > 12) t = t.Substring(0, 12);
                if (nameFocus == 0) playerName = t;
                else if (!tournament) { if (twoPlayer) p2Name = t; else cpuName = t; }
                TouchScreenKeyboard.Status st = phoneKeyboard.status;
                if (st == TouchScreenKeyboard.Status.Done || st == TouchScreenKeyboard.Status.Canceled || st == TouchScreenKeyboard.Status.LostFocus)
                {
                    nameFocus = -1;
                    phoneKeyboard = null;
                    if (hud != null) hud.SetFields(playerName, OppName, -1);
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // KICK FEEL: camera shake, slow motion, ball trail
    // ------------------------------------------------------------------
    void Shake(float amount) { shakeAmp = Mathf.Max(shakeAmp, amount); }

    void SlowMo(float seconds) { slowMoClock = Mathf.Max(slowMoClock, seconds); }

    void UpdateKickFeel()
    {
        float udt = Time.unscaledDeltaTime;
        shakeAmp = Mathf.MoveTowards(shakeAmp, 0f, udt * 1.8f);
        if (slowMoClock > 0f) slowMoClock -= udt;
        // relaxed mode: the shot comes in a bit slower when you're in goal
        float baseTs = relaxed && KeeperIsHuman && (state == State.RunUp || state == State.Flying) ? 0.7f : 1f;
        float ts = slowMoClock > 0f ? 0.25f : baseTs;
        if (!paused && state != State.Menu && !Mathf.Approximately(Time.timeScale, ts))
        {
            Time.timeScale = ts;
            Time.fixedDeltaTime = baseFixedDelta * ts;
        }
        if (trail != null && rb != null)
        {
            bool fast = state == State.Flying && !rb.isKinematic && rb.linearVelocity.magnitude > 10f;
            trail.emitting = fast || (state == State.Flying && shotChip);
        }
    }

    void SetupTrail()
    {
        if (ball == null) return;
        trail = ball.GetComponent<TrailRenderer>();
        if (trail == null) trail = ball.gameObject.AddComponent<TrailRenderer>();
        trail.time = 0.35f;
        trail.minVertexDistance = 0.05f;
        trail.widthCurve = new AnimationCurve(new Keyframe(0f, BallDiameter * 0.9f), new Keyframe(1f, 0f));
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        Shader sh = Shader.Find("Sprites/Default");
        if (sh != null) trail.sharedMaterial = new Material(sh);
        trail.emitting = false;
        SetTrailColour(false);
    }

    // white streak normally, gold when the shot is bent
    void SetTrailColour(bool gold)
    {
        if (trail == null) return;
        Color c = gold ? new Color(1f, 0.8f, 0.25f) : Color.white;
        Gradient g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                  new[] { new GradientAlphaKey(gold ? 0.75f : 0.45f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = g;
    }

    // ------------------------------------------------------------------
    // UNLOCKABLES: ball, kit, skies
    // ------------------------------------------------------------------
    void ApplyBall()
    {
        if (ball == null) return;
        Renderer r = ball.GetComponent<Renderer>();
        if (r == null) return;
        if (ballBaseMat == null) ballBaseMat = r.sharedMaterial != null ? r.sharedMaterial : ballMaterial;
        if (ballBaseMat == null)
        {
            // the ball lost its material (shows pink): fall back to a plain white one so nothing breaks
            ballBaseMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            ballBaseMat.SetColor("_BaseColor", Color.white);
        }
        int b = Progress.Equipped(Progress.Kind.Ball);
        if (!Progress.IsUnlocked(Progress.Kind.Ball, b)) b = 0;
        if (b == 0) { r.sharedMaterial = ballBaseMat; return; }
        Material m = new Material(ballBaseMat);
        if (b == 1) { m.SetColor("_BaseColor", new Color(1f, 0.82f, 0.35f)); m.SetFloat("_Metallic", 0.8f); m.SetFloat("_Smoothness", 0.85f); }
        else if (b == 2)
        {
            m.SetColor("_BaseColor", new Color(0.55f, 1f, 0.95f));
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", new Color(0.2f, 1.2f, 1.4f));
        }
        else { m.SetColor("_BaseColor", new Color(0.78f, 0.55f, 0.32f)); m.SetFloat("_Smoothness", 0.25f); }
        r.sharedMaterial = m;
    }

    // swap the kit on YOUR character (the CPU keeps its normal shirt)
    void ApplyKits()
    {
        int myKit = career ? Progress.CurrentClub().kit : Progress.Equipped(Progress.Kind.Kit);   // career: you wear your club's kit
        ApplyKit(playerHuman, kits7, humanNumber == 7 ? myKit : 0);
        ApplyKit(rival, kits10, humanNumber == 10 ? myKit : 0);
    }

    void ApplyKit(Transform who, Material[] kits, int index)
    {
        if (who == null || kits == null || kits.Length == 0) return;
        if (!career && !Progress.IsUnlocked(Progress.Kind.Kit, index)) index = 0;
        Material want = kits[Mathf.Clamp(index, 0, kits.Length - 1)];
        if (want == null) return;
        foreach (Renderer r in who.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && System.Array.IndexOf(kits, mats[i]) >= 0 && mats[i] != want) { mats[i] = want; changed = true; }
            if (changed) r.sharedMaterials = mats;
        }
    }

    static bool SkyAllowed(Material m)
    {
        string n = m.name.ToLowerInvariant();
        if (n.Contains("alien")) return Progress.IsUnlocked(Progress.Kind.Sky, 1);
        if (n.Contains("space")) return Progress.IsUnlocked(Progress.Kind.Sky, 2);
        return true;
    }

    string[] UnlockedCelebrations()
    {
        if (celebrateStates == null || celebrateStates.Length == 0) return celebrateStates;
        List<string> list = new List<string>();
        for (int i = 0; i < celebrateStates.Length; i++)
            if (i == 0 || Progress.IsUnlocked(Progress.Kind.Celebration, Mathf.Min(i, 2))) list.Add(celebrateStates[i]);
        return list.ToArray();
    }

    // ------------------------------------------------------------------
    // MENUS: stats, locker room, daily challenge
    // ------------------------------------------------------------------
    void RefreshStats()
    {
        if (hud == null) return;
        int[] v = new int[Progress.StatKeys.Length];
        for (int i = 0; i < v.Length; i++) v[i] = Progress.Get(Progress.StatKeys[i]);
        hud.SetStats(Progress.StatNames, v);
    }

    void RefreshLocker()
    {
        if (hud == null) return;
        for (int i = 0; i < Progress.Items.Length; i++)
        {
            Progress.Item it = Progress.Items[i];
            bool un = it.unlocked();
            bool wearable = it.kind == Progress.Kind.Ball || it.kind == Progress.Kind.Kit;
            bool eq = wearable && un && Progress.Equipped(it.kind) == it.index;
            string status = !un ? "LOCKED: " + it.requirement : (eq ? "EQUIPPED" : (wearable ? "CLICK TO EQUIP" : "UNLOCKED"));
            hud.SetLockerCard(i, it.name, status, un, eq || (!wearable && un));
        }
    }

    void RefreshDaily()
    {
        if (hud == null) return;
        Progress.Daily d = Progress.Today();
        int streak = Progress.DailyStreak();
        hud.SetDaily(Progress.DoneToday() ? "DAILY CHALLENGE DONE!  STREAK: " + streak + "  -  COME BACK TOMORROW"
                                          : "TODAY: " + d.text + "     STREAK: " + streak);
    }

    // ------------------------------------------------------------------
    // WALK-OUT: both players walk to their spots with the crowd chanting
    // ------------------------------------------------------------------
    bool StartWalkOut()
    {
        if (!hasWalk || !castMode || player == null || keeper == null || playerAnim == null || keeperAnim == null) return false;
        state = State.WalkOut;
        walkClock = 0f;
        AlignShooter(new Vector3(0f, 1f, GoalZ), true);
        walkToS = player.position;
        walkFromS = walkToS + new Vector3(-0.8f, 0f, -8f);
        walkToK = new Vector3(0f, 0f, KeeperZ);
        walkFromK = new Vector3(1.4f, 0f, KeeperZ - 8f);
        player.SetPositionAndRotation(walkFromS, Quaternion.identity);
        keeper.SetPositionAndRotation(walkFromK, Quaternion.identity);
        playerAnim.CrossFadeInFixedTime("Walk", 0.1f);
        keeperAnim.CrossFadeInFixedTime("Walk", 0.1f);
        reticle.enabled = false;
        hintText.text = "Click to skip";
        if (hud != null) hud.SetPlayVisible(false);
        return true;
    }

    void UpdateWalkOut(bool pressed)
    {
        walkClock += Time.deltaTime;
        float u = Mathf.Clamp01(walkClock / WalkDuration);
        player.position = Vector3.Lerp(walkFromS, walkToS, u);
        player.rotation = Quaternion.identity;
        keeper.position = Vector3.Lerp(walkFromK, walkToK, u);
        keeper.rotation = Quaternion.LookRotation(walkToK - walkFromK);
        if (u >= 1f || pressed) EndWalkOut();
    }

    void EndWalkOut()
    {
        if (hud != null) hud.SetPlayVisible(true);
        ResetBall();
    }

    // ------------------------------------------------------------------
    // SOUND: menu music, crowd chant, commentary
    // ------------------------------------------------------------------
    public AudioClip postSound, chantSound, menuMusic, whooshSound, clickSound, whistleShortSound;
    public AudioClip oohSound, footstepSound, clapChantSound;
    AudioClip diveSound, gloveSound, bounceSound;   // loaded from Assets/Resources/Sfx
    float lastBounceTime = -1f;
    AudioClip hoverSound, selectSound, swishSound;   // menu sounds, from Assets/Resources/Sfx
    int lastHoverIdx = -1;
    public AudioClip menuMusic2, gameMusic, goalHornSound, anthemSound;
    AudioSource gameMusicSrc;
    readonly List<AudioClip> menuTracks = new List<AudioClip>();
    int menuTrack;
    bool wasMenuish = true;
    float musicVolume = 1f;
    Vector3 lastCross;
    AudioSource stepSrc;
    int stepIndex;
    // drop voice clips into Assets/Sounds/Commentary named Goal..., Save..., Miss..., Post..., Win..., SuddenDeath... and rebuild
    public AudioClip[] commGoal, commSave, commMiss, commPost, commWin, commSudden;
    AudioSource music, chant, voice;
    bool suddenAnnounced;

    AudioSource MakeSource(bool loop, AudioClip clip)
    {
        AudioSource a = gameObject.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        a.loop = loop;
        a.volume = 0f;
        if (clip != null)
        {
            a.clip = clip;
            if (loop) a.Play();
        }
        return a;
    }

    // a soft tick when the pointer moves onto a menu tile
    void HoverTick()
    {
        if (hud == null) return;
        if (hud.hoverIndex != lastHoverIdx)
        {
            if (hud.hoverIndex >= 0) PlaySound(hoverSound, 0.3f);
            lastHoverIdx = hud.hoverIndex;
        }
    }

    void Click()
    {
        PlaySound(selectSound != null ? selectSound : clickSound != null ? clickSound : kickSound, 0.6f);
    }

    void UpdateMusic()
    {
        bool menuish = state == State.Menu || state == State.Finished;
        if (music != null)
        {
            // a different menu track each time you come back to the menus
            if (menuish && !wasMenuish && menuTracks.Count > 1 && music.volume < 0.05f)
            {
                menuTrack = (menuTrack + 1) % menuTracks.Count;
                music.clip = menuTracks[menuTrack];
                music.Play();
            }
            music.volume = Mathf.MoveTowards(music.volume, menuish ? 0.35f : 0f, Time.unscaledDeltaTime * 0.35f);
        }
        wasMenuish = menuish;
        if (gameMusicSrc != null)
        {
            // quiet match music under the crowd; it drops right down while you line up and strike the kick
            float gm = 0f;
            if (!menuish && state != State.WalkOut) gm = (state == State.Charging || state == State.RunUp) ? 0.03f : (state == State.Replay ? 0.06f : 0.12f);
            gameMusicSrc.volume = Mathf.MoveTowards(gameMusicSrc.volume, gm * musicVolume, Time.unscaledDeltaTime * 0.3f);
        }
        if (chant != null)
        {
            // the crowd starts chanting as the shootout gets tight, loudest in sudden death
            float target = 0f;
            bool live = state == State.Aiming || state == State.Charging || state == State.RunUp;
            if (live)
            {
                bool sudden = shots[0] >= shotsPerSide && shots[1] >= shotsPerSide;
                bool late = shots[0] + shots[1] >= shotsPerSide * 2 - 2;
                target = sudden ? 0.6f : (late ? 0.3f : 0.1f);
            }
            if (state == State.WalkOut) target = 0.75f;   // the crowd sings as the players walk out
            bool hush = state == State.Charging || state == State.RunUp;   // everyone holds their breath
            if (hush) target = 0f;
            chant.volume = Mathf.MoveTowards(chant.volume, target, Time.deltaTime * (hush ? 1.5f : 0.5f));
        }
    }

    // load every sound while the game starts, so nothing hitches the first time it plays
    void PreloadAudio()
    {
        AudioClip[] singles = { kickSound, netSound, whistleSound, crowdAmbience, goalCheer, reactionCheer, saveCheer, postSound, chantSound,
                                menuMusic, whooshSound, clickSound, whistleShortSound, oohSound, footstepSound, clapChantSound,
                                menuMusic2, gameMusic, goalHornSound, anthemSound, diveSound, gloveSound, bounceSound, hoverSound, selectSound, swishSound };
        foreach (AudioClip c in singles) PreloadClip(c);
        foreach (AudioClip[] pool in new[] { commGoal, commSave, commMiss, commPost, commWin, commSudden })
            if (pool != null) foreach (AudioClip c in pool) PreloadClip(c);
    }

    static void PreloadClip(AudioClip c)
    {
        if (c != null && c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();
    }

    void Commentate(string line, AudioClip[] pool)
    {
        if (hud != null) hud.ShowCaption(line);
        if (voice != null && pool != null && pool.Length > 0)
        {
            AudioClip c = pool[Random.Range(0, pool.Length)];
            if (c != null) { voice.volume = 1f; voice.PlayOneShot(c, 1f); }
        }
    }

    static string Pick(string[] lines) { return lines[Random.Range(0, lines.Length)]; }

    void CommentateOutcome(Outcome outcome)
    {
        bool high = ball != null && ball.position.y > 1.8f;
        switch (outcome)
        {
            case Outcome.Goal:
                Commentate(high ? Pick(new[] { "TOP BINS! UNSTOPPABLE!", "RIGHT INTO THE TOP CORNER!" })
                                : Pick(new[] { "WHAT A FINISH!", "IT'S IN! NO CHANCE FOR THE KEEPER!", "BURIED IT!", "COOL AS YOU LIKE!" }), commGoal);
                break;
            case Outcome.Saved:
                Commentate(Pick(new[] { "WHAT A SAVE!", "DENIED! BRILLIANT GOALKEEPING!", "HE'S GUESSED RIGHT!", "STRONG HANDS! KEPT OUT!" }), commSave);
                break;
            case Outcome.Post:
                Commentate(Pick(new[] { "OFF THE WOODWORK!", "IT CRASHES OFF THE POST!" }), commPost);
                break;
            case Outcome.Over:
                Commentate(Pick(new[] { "HE'S SKIED IT!", "THAT'S GONE INTO ROW Z!" }), commMiss);
                break;
            case Outcome.Wide:
                Commentate(Pick(new[] { "WIDE OF THE POST!", "DRAGGED IT WIDE!" }), commMiss);
                break;
            default:
                Commentate(Pick(new[] { "NOT ENOUGH ON IT!", "A TAME EFFORT!" }), commMiss);
                break;
        }
    }

    // ------------------------------------------------------------------
    // KEEPER REACTIONS
    // ------------------------------------------------------------------
    float keeperReactTimer = -1f;
    string keeperReactState = "Idle";
    Transform resultFocus;

    void UpdateKeeperReaction()
    {
        if (keeperReactTimer < 0f) return;
        keeperReactTimer -= Time.deltaTime;
        if (keeperReactTimer > 0f) return;
        keeperReactTimer = -1f;
        if (keeperAnim != null)
        {
            keeperAnim.speed = 1f;
            keeperAnim.CrossFadeInFixedTime(keeperReactState, 0.4f);
        }
    }

    // ------------------------------------------------------------------
    // REPLAY: every kick is recorded; goals, saves and post hits are played back in slow motion
    // ------------------------------------------------------------------
    class ReplayFrame
    {
        public float t;
        public Vector3 bp, sp, kp;
        public Quaternion br, sr, kr;
        public int sh, kh;
        public float sn, kn;
        public float[] net;
    }

    const float ReplaySpeed = 0.4f;
    readonly List<ReplayFrame> rec = new List<ReplayFrame>();
    bool recording, replayPending, replayCut;
    float recClock, replayClock, replayLen;
    Outcome replayOutcome;
    int replayCam, replayIndex;

    void RecordFrame()
    {
        if (!recording) return;
        if (state != State.RunUp && state != State.Flying && state != State.Result) { recording = false; return; }
        if ((state == State.Result && resultTotal - resultTimer > 0.85f) || rec.Count >= 900) { recording = false; return; }
        recClock += Time.deltaTime;
        ReplayFrame f = new ReplayFrame();
        f.t = recClock;
        f.bp = ball.position;
        f.br = ball.rotation;
        if (player != null) { f.sp = player.position; f.sr = player.rotation; }
        if (keeper != null) { f.kp = keeper.position; f.kr = keeper.rotation; }
        if (playerAnim != null)
        {
            AnimatorStateInfo i = playerAnim.GetCurrentAnimatorStateInfo(0);
            f.sh = i.fullPathHash; f.sn = i.normalizedTime;
        }
        if (keeperAnim != null)
        {
            AnimatorStateInfo i = keeperAnim.GetCurrentAnimatorStateInfo(0);
            f.kh = i.fullPathHash; f.kn = i.normalizedTime;
        }
        if (netDisp != null) f.net = (float[])netDisp.Clone();
        rec.Add(f);
    }

    void StartReplay()
    {
        replayPending = false;
        recording = false;
        MaybeSaveReel();
        if (rec.Count < 5) { NextKick(); return; }
        state = State.Replay;
        replayClock = 0f;
        replayIndex = 0;
        replayLen = rec[rec.Count - 1].t;
        if (!rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
        rb.isKinematic = true;
        if (playerAnim != null) playerAnim.speed = 0f;
        if (keeperAnim != null) keeperAnim.speed = 0f;
        if (replayOutcome == Outcome.Saved) replayCam = 2;
        else if (replayOutcome == Outcome.Goal) replayCam = Random.Range(0, 2);
        else replayCam = 1;
        replayCut = true;
        messageText.text = "";
        if (hud != null) hud.replay = true;
        PlaySound(whooshSound, 0.7f);
        ApplyFrame(0f);
    }

    void UpdateReplay(bool pressed)
    {
        replayClock += Time.deltaTime * ReplaySpeed;
        ApplyFrame(replayClock);
        if (pressed || replayClock >= replayLen) EndReplay();
    }

    void ApplyFrame(float t)
    {
        while (replayIndex < rec.Count - 2 && rec[replayIndex + 1].t <= t) replayIndex++;
        ReplayFrame a = rec[replayIndex], b = rec[Mathf.Min(replayIndex + 1, rec.Count - 1)];
        float u = b.t > a.t ? Mathf.Clamp01((t - a.t) / (b.t - a.t)) : 0f;
        Vector3 bpos = Vector3.Lerp(a.bp, b.bp, u);
        Quaternion brot = Unit(Quaternion.Slerp(a.br, b.br, u));
        rb.position = bpos;
        rb.rotation = brot;
        ball.position = bpos;
        ball.rotation = brot;
        if (player != null) { player.position = Vector3.Lerp(a.sp, b.sp, u); player.rotation = Unit(Quaternion.Slerp(a.sr, b.sr, u)); }
        if (keeper != null) { keeper.position = Vector3.Lerp(a.kp, b.kp, u); keeper.rotation = Unit(Quaternion.Slerp(a.kr, b.kr, u)); }
        if (playerAnim != null && a.sh != 0) playerAnim.Play(a.sh, 0, a.sh == b.sh ? Mathf.Lerp(a.sn, b.sn, u) : a.sn);
        if (keeperAnim != null && a.kh != 0) keeperAnim.Play(a.kh, 0, a.kh == b.kh ? Mathf.Lerp(a.kn, b.kn, u) : a.kn);
        if (a.net != null && netDisp != null && a.net.Length == netDisp.Length && netMesh != null)
        {
            System.Array.Copy(a.net, netDisp, netDisp.Length);
            WriteNetVertices();
            netMesh.vertices = netVerts;
        }
    }

    void EndReplay()
    {
        if (hud != null) hud.replay = false;
        if (playerAnim != null) playerAnim.speed = 1f;
        if (keeperAnim != null) keeperAnim.speed = 1f;
        PlaySound(whooshSound, 0.5f);
        NextKick();
    }

    void ReplayCamera()
    {
        Vector3 b = ball.position;
        Vector3 pos, look;
        switch (replayCam)
        {
            case 0:   // net cam: behind the goal, looking back out through the net
                pos = new Vector3(Mathf.Clamp(b.x, -3f, 3f) * 0.4f + 1.2f, 1.5f, NetBackZ + 2.2f);
                look = Vector3.Lerp(b, new Vector3(0f, 1f, GoalZ), 0.3f);
                break;
            case 1:   // side-on, like the TV camera
                pos = new Vector3(10f, 1.7f, Mathf.Clamp(b.z, 0f, GoalZ) - 1f);
                look = b + Vector3.up * 0.3f;
                break;
            default:  // close to the post, watching the keeper
                pos = new Vector3(5.5f, 1.3f, GoalZ - 2.5f);
                look = Vector3.Lerp(b, keeper != null ? keeper.position + Vector3.up : b, 0.5f);
                break;
        }
        if (replayCut)
        {
            replayCut = false;
            cam.transform.position = pos;
            cam.transform.rotation = Quaternion.LookRotation(look - pos);
            return;
        }
        float k = 1f - Mathf.Exp(-6f * Time.deltaTime);
        cam.transform.position = Vector3.Lerp(cam.transform.position, pos, k);
        Vector3 dir = look - cam.transform.position;
        if (dir.sqrMagnitude > 0.0001f) cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(dir), Mathf.Clamp01(k * 1.5f));
    }

    // ------------------------------------------------------------------
    // AIMING
    // ------------------------------------------------------------------
    void UpdateAim(Mouse mouse)
    {
        // The area the reticle can move in = the goal mouth plus a little extra around it.
        Vector3 a = cam.WorldToScreenPoint(new Vector3(-GoalHalfWidth - 1f, 0f, GoalZ));
        Vector3 b = cam.WorldToScreenPoint(new Vector3(GoalHalfWidth + 1f, GoalHeight + 0.9f, GoalZ));
        aimRect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        // sensitivity scales how far the pointer is from the middle of the goal; invert flips up/down
        // (mouse only: a finger aims exactly where it touches, the gamepad applies them to the stick)
        Vector2 m = ptrPos;
        Vector2 mid = aimRect.center;
        if (ptrSource == PtrMouse)
        {
            m = mid + (m - mid) * aimSensitivity;
            if (invertY) m.y = mid.y - (m.y - mid.y);
        }
        m.x = Mathf.Clamp(m.x, aimRect.xMin, aimRect.xMax);
        m.y = Mathf.Clamp(m.y, aimRect.yMin, aimRect.yMax);
        reticle.rectTransform.position = m;

        Ray ray = cam.ScreenPointToRay(m);
        Plane goalPlane = new Plane(Vector3.back, new Vector3(0f, 0f, GoalZ));
        float distance;
        if (goalPlane.Raycast(ray, out distance)) aimPoint = ray.GetPoint(distance);

        // nerves: in sudden death your aim drifts a little
        if (PressureNow > 0f && ShooterIsHuman && state == State.Aiming)
        {
            float t = Time.time;
            float amp = 0.35f * PressureNow;
            aimPoint.x += (Mathf.PerlinNoise(t * 1.3f, 0.1f) - 0.5f) * 2f * amp;
            aimPoint.y += (Mathf.PerlinNoise(0.7f, t * 1.1f) - 0.5f) * 2f * amp * 0.7f;
            reticle.rectTransform.position = cam.WorldToScreenPoint(aimPoint);
        }
    }

    // ------------------------------------------------------------------
    // SHOOTING
    // ------------------------------------------------------------------
    void KeepReticleOnTarget()
    {
        // the camera moves while charging, so keep the reticle glued to the world target
        reticle.rectTransform.position = cam.WorldToScreenPoint(aimPoint);
    }

    // The CPU picks a spot like a real penalty taker: low corners most of the time, sometimes high or down the middle.
    void PlanCpuShot()
    {
        float r = Random.value;
        float side = Random.value < 0.5f ? -1f : 1f;
        float x, y;
        if (r < 0.45f) { x = side * Random.Range(2.2f, 2.9f); y = Random.Range(0.3f, 0.7f); }        // low corner
        else if (r < 0.70f) { x = side * Random.Range(2.0f, 2.8f); y = Random.Range(1.5f, 1.95f); } // high corner
        else if (r < 0.88f) { x = side * Random.Range(1.2f, 2.0f); y = Random.Range(0.6f, 1.3f); }  // mid height
        else { x = Random.Range(-0.5f, 0.5f); y = Random.Range(0.5f, 1.6f); }                      // down the middle
        x *= CpuAimInset[Diff];
        cpuAim = new Vector3(x, y, GoalZ);
        float err = CpuPowerError[Diff];
        cpuPower = SweetSpot + Random.Range(-err, err);
        // only the hard CPU bends it, and only a little; good CPUs sometimes hit a rocket
        curve = (Diff >= 2 && Random.value < 0.3f) ? Random.Range(0.25f, 0.5f) * (Random.value < 0.5f ? -1f : 1f) : 0f;
        shotPowerful = Diff >= 2 && Random.value < 0.15f;

        // he's been watching where you dive: goes the other way (better kickers do it more)
        cpuScouted = false;
        if (KeeperIsHuman && diveHist.Count >= 2 && Diff >= 1 && Random.value < 0.25f + 0.12f * Diff)
        {
            int sum = 0;
            for (int i = Mathf.Max(0, diveHist.Count - 4); i < diveHist.Count; i++) sum += diveHist[i];
            if (sum != 0)
            {
                cpuAim.x = -Mathf.Sign(sum) * Random.Range(2.1f, 2.8f);
                cpuScouted = true;
            }
            else if (Random.value < 0.6f)
                cpuAim.x = (Random.value < 0.5f ? -1f : 1f) * Random.Range(2.2f, 2.8f);   // you stay central: he picks a corner
        }
        if (cpuScouted && hud != null && Random.value < 0.5f) hud.ShowCaption("HE'S BEEN WATCHING WHERE YOU LIKE TO DIVE...");
    }

    void StartRunUp(float shotPower)
    {
        // a smart CPU looks at where the human keeper is standing and goes the other way
        if (!ShooterIsHuman && KeeperIsHuman && Mathf.Abs(keeperShuffleX) > 0.6f && Random.value < 0.35f + 0.2f * Diff)
            cpuAim.x = -Mathf.Sign(keeperShuffleX) * Mathf.Abs(cpuAim.x < 0.8f && cpuAim.x > -0.8f ? 2.4f : cpuAim.x);
        if (!ShooterIsHuman && shooterRattled && Random.value < 0.55f)
        {
            // the keeper's antics got to him: the shot drifts
            cpuAim += new Vector3(Random.Range(-0.6f, 0.6f), Random.Range(0f, 0.45f), 0f);
            pendingRattle = true;
        }
        if (!ShooterIsHuman) aimPoint = cpuAim;
        SetTrailColour(Mathf.Abs(curve) > 0.05f || shotChip);

        pendingPower = shotPower;
        runClock = 0f;
        animTime = 0f;
        stepIndex = 0;
        footPrevValid = false;
        runStyle = ShooterIsHuman ? humanRunStyle : (Diff >= 1 && Random.value < 0.5f ? Random.Range(1, 4) : RunNormal);   // CPU kickers mix it up too
        hintText.text = "";
        // he only opens his body towards the target during the run-up, like a real penalty taker
        Vector3 aimFor = ShooterIsHuman ? aimPoint : cpuAim;
        Vector3 ad = aimFor - ball.position;
        baseYaw = Mathf.Atan2(SpotDir.x, SpotDir.z) * Mathf.Rad2Deg;   // 0 for a penalty; angled for a free kick from the side
        runYaw = baseYaw + Mathf.Clamp(Mathf.DeltaAngle(baseYaw, Mathf.Atan2(ad.x, ad.z) * Mathf.Rad2Deg), -16f, 16f);
        // a good CPU kicker opens his body one way and then wraps his foot round it: sends you the wrong way
        cpuFaked = !ShooterIsHuman && Diff >= 2 && Random.value < 0.2f + 0.1f * (Diff - 2);
        if (cpuFaked) runYaw = baseYaw - (runYaw - baseYaw) * 0.8f;
        state = State.RunUp;
        if (playerAnim != null) playerAnim.CrossFadeInFixedTime("Kick", 0.05f);
        lastFootDist = 99f;
        rec.Clear();          // start recording for the replay
        recording = true;
        recClock = 0f;
    }

    // Samples the Kick animation once to find where the kicking foot ends up when it strikes the ball,
    // so the player can always be placed so his foot meets the ball - whichever way he is facing.
    System.Collections.IEnumerator MeasureKickFootLater()
    {
        yield return null;   // the animator is only fully ready after its first update
        yield return null;
        MeasureKickFoot();
        // the measuring leaves the body on Idle; if the walk-out is already under way, put the walk back
        if (state == State.WalkOut)
        {
            Animator walker = animHuman != null ? animHuman : playerAnim;
            if (walker != null) walker.CrossFadeInFixedTime("Walk", 0.1f);
        }
        if (state == State.Menu || state == State.Aiming) AlignShooter(new Vector3(0f, 1f, GoalZ), true);
    }

    void MeasureKickFoot()
    {
        Animator a = animHuman != null ? animHuman : playerAnim;
        Transform root = playerHuman != null ? playerHuman : player;
        if (a == null || root == null || a.runtimeAnimatorController == null || !a.isHuman) return;
        AnimationClip kick = null;
        foreach (AnimationClip c in a.runtimeAnimatorController.animationClips)
            if (c != null && c.name.ToLower().Contains("kick")) { kick = c; break; }
        if (kick == null || kick.length <= 0f) return;

        Vector3 savedPos = root.position;
        Quaternion savedRot = root.rotation;
        root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Transform rf = a.GetBoneTransform(HumanBodyBones.RightFoot);
        Transform lf = a.GetBoneTransform(HumanBodyBones.LeftFoot);
        if (rf == null || lf == null) { root.SetPositionAndRotation(savedPos, savedRot); return; }

        a.Play("Kick", 0, 0f);
        a.Update(0f);
        Vector3 r0 = rf.position, l0 = lf.position;
        a.Play("Kick", 0, Mathf.Clamp01(kickContactTime / kick.length));
        a.Update(0f);
        Vector3 r1 = rf.position, l1 = lf.position;
        // the kicking foot is the one that moved the most
        bool right = (r1 - r0).sqrMagnitude >= (l1 - l0).sqrMagnitude;
        kickFoot = right ? HumanBodyBones.RightFoot : HumanBodyBones.LeftFoot;
        footLocal = right ? r1 : l1;
        footLocal.y = 0f;
        // a kick with a run-up always has the foot well in front at contact; anything else means the sample failed
        footReady = footLocal.z > 0.3f;
        if (!footReady) footLocal = new Vector3(0.15f, 0f, 1.2f);   // sensible guess until the first real kick corrects it
        footReady = true;

        a.Play("Idle", 0, 0f);
        a.Update(0f);
        root.SetPositionAndRotation(savedPos, savedRot);
    }

    // After each kick: if the foot was not where we expected at contact, correct the stored offset
    // so the next kick lines up exactly.
    void LearnFoot(Vector3 footWorld)
    {
        if (player == null) return;
        Vector3 local = Quaternion.Inverse(player.rotation) * (footWorld - player.position);
        local.y = 0f;
        if (local.z < 0.1f) return;   // nonsense sample
        footLocal = Vector3.Lerp(footLocal, local, 0.8f);
        footReady = true;
    }

    // Turns the shooter towards where the shot is going (left shot = kicks to the left) and places him
    // so his foot meets the ball at the moment of contact.
    void AlignShooter(Vector3 aim, bool snap)
    {
        if (ball == null) return;
        Vector3 d = aim - ball.position;
        d.y = 0f;
        float yaw = d.sqrMagnitude > 0.01f ? Mathf.Clamp(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -35f, 35f) : 0f;
        PlaceShooter(yaw, yaw, snap);
    }

    // yaw = which way he faces now; strikeYaw = the direction he will hit it (fixes the strike point)
    void PlaceShooter(float yaw, float strikeYaw, bool snap)
    {
        if (!footReady || player == null || playerAnim == null || ball == null) return;
        Vector3 b = ball.position;
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 dir = Quaternion.Euler(0f, strikeYaw, 0f) * Vector3.forward;
        Vector3 contact = b - dir * 0.13f;            // the foot strikes just behind the ball's centre
        Vector3 f = rot * footLocal;
        Vector3 pos = new Vector3(contact.x - f.x, 0f, contact.z - f.z);
        if (snap)
        {
            player.SetPositionAndRotation(pos, rot);
            return;
        }
        float k = 1f - Mathf.Exp(-10f * Time.deltaTime);
        player.position = Vector3.Lerp(player.position, pos, k);
        player.rotation = Quaternion.Slerp(player.rotation, rot, k);
    }

    void UpdateRunUp()
    {
        runClock += Time.deltaTime;
        float t = Mathf.Clamp01(runClock / RunUpTime);
        if (ShooterIsHuman) KeepReticleOnTarget();

        // animated player: the Kick animation does the run-up, we just wait for the foot to hit the ball
        if (playerAnim != null)
        {
            Transform foot = playerAnim.GetBoneTransform(kickFoot);
            if (foot == null)
            {
                if (runClock >= kickContactTime) Launch(pendingPower);
                return;
            }
            // run-up style: the animation speed changes (stutter = a pause half way, jab = quick, long = slower and fuller)
            float kc = kickContactTime;
            float sp = 1f;
            if (runStyle == RunJab) sp = 1.3f;
            else if (runStyle == RunLong) sp = 0.85f;
            else if (runStyle == RunStutter && animTime > kc * 0.3f && animTime < kc * 0.3f + 0.08f) sp = 0.22f;
            playerAnim.speed = sp;
            animTime += Time.deltaTime * sp;
            // boots on the grass
            if (stepSrc != null && footstepSound != null && stepIndex < 5 && animTime > kc * (0.12f + stepIndex * 0.17f))
            {
                stepIndex++;
                stepSrc.pitch = Random.Range(0.88f, 1.12f);
                stepSrc.PlayOneShot(footstepSound, 0.35f + 0.1f * stepIndex);
            }

            // turn towards the target late in the run-up, pivoting round the strike point so the foot still meets the ball
            float turn = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((animTime - kc * 0.35f) / (kc * 0.5f)));
            PlaceShooter(Mathf.LerpAngle(baseYaw, runYaw, turn), runYaw, false);

            // the ball leaves on the forward swing of the kicking foot: when the foot reaches it, or has just gone past it.
            // Never before the strike moment of the animation (the back-lift used to set it off too early).
            Vector3 fp = foot.position, bp = ball.position;
            Vector3 strikeDir = Quaternion.Euler(0f, runYaw, 0f) * Vector3.forward;
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            float fwdSpeed = footPrevValid ? Vector3.Dot(fp - lastFootPos, strikeDir) / dt : 0f;
            lastFootPos = fp;
            footPrevValid = true;
            float dist = Vector3.Distance(fp, bp);
            bool window = animTime > kc - 0.1f;
            bool touching = window && dist < 0.32f && fwdSpeed > 0.5f;
            bool passing = window && fwdSpeed > 0.5f && Vector3.Dot(fp - bp, strikeDir) > 0.03f;
            if (touching || passing || animTime >= kc + 0.06f)
            {
                if ((touching || passing) && Mathf.Abs(animTime - kc) < 0.12f) LearnFoot(fp);
                playerAnim.speed = 1f;
                Launch(pendingPower);
            }
            return;
        }

        // player runs up to the ball
        float run = Mathf.SmoothStep(0f, 1f, t);
        player.position = Vector3.Lerp(PlayerStart, PlayerKick, run);
        player.rotation = Quaternion.LookRotation(new Vector3(0f, 0f, 1f));

        // leg swing: back-swing, then strike
        float swing;
        if (t < 0.6f) swing = Mathf.Lerp(0f, 55f, t / 0.6f);
        else swing = Mathf.Lerp(55f, -65f, (t - 0.6f) / 0.4f);
        kickLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
        otherLeg.localRotation = Quaternion.Euler(-swing * 0.4f, 0f, 0f);

        if (runClock >= RunUpTime) Launch(pendingPower);
    }

    void Launch(float shotPower)
    {
        // Aiming works out the direction as if you had hit it with the sweet-spot power.
        // Your real power then scales that: soft = falls short, hard = flies high.
        float wrong = Mathf.Abs(shotPower - SweetSpot);
        Vector3 target = aimPoint;
        float styleWobble = runStyle == RunJab ? 1.5f : (runStyle == RunStutter ? 1.2f : (runStyle == RunLong ? 0.8f : 1f));
        target.x += Random.Range(-1f, 1f) * wrong * Wobble * (shotPowerful ? 3f : 1f) * styleWobble;
        if (shotPowerful) target.y += Random.Range(-0.15f, 0.35f);   // power shots are wild
        target.y = Mathf.Max(target.y, 0.05f);

        float sweetSpeed = Mathf.Lerp(MinSpeed, MaxSpeed, SweetSpot);
        float speed = Mathf.Lerp(MinSpeed, MaxSpeed, shotPower);

        Vector3 from = ball.position;
        Vector3 toTarget = target - from;
        float time = toTarget.magnitude / sweetSpeed;
        Vector3 velocity = toTarget / time;
        velocity.y += 0.5f * Mathf.Abs(Physics.gravity.y) * time;   // cancel out the drop at sweet-spot power
        velocity *= speed / sweetSpeed;
        if (shotPower > SweetSpot) velocity.y += (shotPower - SweetSpot) * LoftBoost;

        // curved shot: aim a little to the other side, then a sideways push bends the ball back onto the target
        curveAccel = curve * CurveAccel;
        float flightTime = time * sweetSpeed / Mathf.Max(0.1f, speed);
        velocity.x -= 0.5f * curveAccel * flightTime;

        if (shotPowerful) velocity *= 1.35f;   // rocket: much faster, harder to react to
        else if (runStyle == RunLong) velocity *= 1.08f;   // a long run puts more on it
        if (shotChip)
        {
            // panenka: a slow lob that drops onto the aim point
            const float T = 1.05f;
            Vector3 d = target - from;
            velocity = new Vector3(d.x / T, (d.y + 0.5f * Mathf.Abs(Physics.gravity.y) * T * T) / T, d.z / T);
            curveAccel = 0f;
        }

        if (!KeeperIsHuman) KeeperDecide(target);
        if (trail != null) { trail.Clear(); trail.emitting = false; }
        PlaySound(kickSound, 1f);
        if (Stadium.Instance != null)
        {
            // turf and dust fly up, and a scuff is left by the spot
            Stadium.Instance.KickTurf(ball.position - Vector3.up * 0.08f, velocity);
            if (ShooterIsHuman) { Rumble(ShooterPad(), 0.25f, shotPowerful ? 1f : 0.6f, 0.14f); Vibrate(35); }
            float yaw = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
            Stadium.Instance.AddDivot(ball.position + new Vector3(Random.Range(-0.12f, 0.12f), 0f, -Random.Range(0.12f, 0.3f)), yaw + Random.Range(-15f, 15f));
        }

        wallJumpClock = 0f;   // the wall jumps as the ball is struck
        rb.isKinematic = false;
        rb.linearVelocity = velocity;
        rb.angularVelocity = Vector3.Cross(Vector3.up, velocity) / (BallDiameter * 0.5f) * 0.4f + Vector3.up * (-curve * 30f);

        hitPost = false;
        keeperHit = false;
        netTouched = false;
        crossed = false;
        shotTimer = 0f;
        prevPos = ball.position;
        reticle.enabled = !ShooterIsHuman && !userDived;
        state = State.Flying;
    }

    void UpdateFlight()
    {
        shotTimer += Time.deltaTime;
        Vector3 p = ball.position;

        // Did the ball just cross the goal line this frame?
        if (!crossed && prevPos.z < GoalZ && p.z >= GoalZ)
        {
            crossed = true;
            float f = (GoalZ - prevPos.z) / (p.z - prevPos.z);
            Vector3 at = Vector3.Lerp(prevPos, p, f);
            lastCross = at;
            bool insideX = Mathf.Abs(at.x) < GoalHalfWidth - 0.05f;
            bool insideY = at.y < GoalHeight - 0.05f;
            if (insideX && insideY)
            {
                lastTopBins = Mathf.Abs(at.x) > 2.55f && at.y > 1.6f;   // right up in the corner
                netPunch = lastTopBins ? 2.3f : (shotPowerful ? 1.7f : 1f);
                PlaySound(netSound, Mathf.Clamp(rb.linearVelocity.magnitude / 22f, 0.45f, 1f));   // harder shot, louder net
                Finish(Outcome.Goal);
            }
            else if (keeperHit) Finish(Outcome.Saved);
            else if (hitPost) Finish(Outcome.Post);
            else if (!insideY && insideX) Finish(Outcome.Over);
            else Finish(Outcome.Wide);
            return;
        }
        prevPos = p;

        // The keeper got a hand to it and it did not go in
        if (keeperHit)
        {
            savedClock += Time.deltaTime;
            if (savedClock > 0.9f) { Finish(Outcome.Saved); return; }
        }

        // The ball never reached the line (blocked, stopped or went the wrong way).
        bool stopped = shotTimer > 1f && rb.linearVelocity.magnitude < 0.4f;
        if (stopped || shotTimer > 5f || p.z < spotPos.z - 12f)
        {
            if (hitPost) Finish(Outcome.Post);
            else if (p.z < GoalZ - 0.5f) Finish(Outcome.Short);
            else Finish(Outcome.Miss);
        }
    }

    void OnBallHit(Collision c)
    {
        if (state != State.Flying) return;
        string n = c.collider.name;
        if (n == "GoalPost" || n == "Crossbar")
        {
            hitPost = true;
            postShake = 1f;
            Shake(0.55f);
            SlowMo(0.22f);
            PlaySound(postSound != null ? postSound : kickSound, Mathf.Clamp(c.relativeVelocity.magnitude / 20f, 0.4f, 1f));
        }
        if (n == "FreeKickWall" && !wallHit)
        {
            wallHit = true;
            Shake(0.35f);
            PlaySound(kickSound, 0.6f);
            Rumble(ShooterPad(), 0.6f, 0.3f, 0.2f);
        }
        bool isKeeper = keeper != null && c.collider.transform.IsChildOf(keeper);
        // ball landing on the turf
        if (!isKeeper && n != "GoalPost" && n != "Crossbar" && n != "FreeKickWall" && bounceSound != null
            && c.contactCount > 0 && c.GetContact(0).normal.y > 0.7f && c.relativeVelocity.magnitude > 2f && Time.time - lastBounceTime > 0.12f)
        {
            lastBounceTime = Time.time;
            PlaySound(bounceSound, Mathf.Clamp(c.relativeVelocity.magnitude / 14f, 0.2f, 0.8f));
        }
        if (isKeeper && !keeperHit)
        {
            Shake(0.3f);
            keeperHit = true;
            savedClock = 0f;
            PlaySound(gloveSound != null ? gloveSound : kickSound, Mathf.Clamp(c.relativeVelocity.magnitude / 18f, 0.5f, 1f));
        }
    }

    void Finish(Outcome outcome)
    {
        int side = humanKicking ? 0 : 1;
        bool goal = outcome == Outcome.Goal;
        ballScored = goal;
        lastGoalHuman = goal && side == 0;
        if (!goal) lastTopBins = false;
        kicks++;
        shots[side]++;
        if (goal) score[side]++;
        goals = score[0];
        results[side].Add(goal ? 1 : 0);

        // good news for YOU = you score, or the CPU fails (2 players: goals and saves both get the gold banner)
        bool good = twoPlayer ? (goal || outcome == Outcome.Saved) : (humanKicking ? goal : !goal);

        string msg;
        if (twoPlayer)
        {
            switch (outcome)
            {
                case Outcome.Goal: msg = ShooterName + " SCORES!"; break;
                case Outcome.Saved: msg = KeeperName + " SAVES!"; break;
                case Outcome.Post: msg = "OFF THE POST!"; break;
                case Outcome.Over: msg = "OVER THE BAR!"; break;
                default: msg = ShooterName + " MISSES!"; break;
            }
        }
        else
        {
            switch (outcome)
            {
                case Outcome.Goal: msg = humanKicking ? "GOAL!" : cpuName + " SCORES!"; break;
                case Outcome.Saved: msg = humanKicking ? "SAVED!" : "GREAT SAVE!"; break;
                case Outcome.Post: msg = "OFF THE POST!"; break;
                case Outcome.Over: msg = humanKicking ? "OVER THE BAR!" : cpuName + " MISSES!"; break;
                case Outcome.Wide: msg = humanKicking ? "WIDE!" : cpuName + " MISSES!"; break;
                case Outcome.Short: msg = humanKicking ? "NOT ENOUGH POWER!" : cpuName + " MISSES!"; break;
                default: msg = humanKicking ? "MISSED!" : cpuName + " MISSES!"; break;
            }
        }
        if (wallHit && !goal) msg = "OFF THE WALL!";
        messageText.text = msg;
        messageText.color = good ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.45f, 0.4f);
        reticle.enabled = false;
        RefreshHud();
        resultTimer = ResultDelay;
        if (playerAnim != null) resultTimer = goal ? 4.5f : 3.6f;   // long enough to see the reaction
        resultTotal = resultTimer;
        state = State.Result;

        // the kicker reacts: celebrates a goal, hangs his head otherwise
        if (playerAnim != null)
            playerAnim.CrossFadeInFixedTime(PickState(goal ? (side == 0 ? UnlockedCelebrations() : celebrateStates) : disappointStates), 0.25f);
        // ...and a moment later the keeper reacts the other way
        keeperReactTimer = (castMode && keeperAnim != null) ? 0.9f : -1f;
        keeperReactState = PickState(goal ? disappointStates : celebrateStates);
        resultFocus = (outcome == Outcome.Saved && castMode && keeper != null) ? keeper : player;
        // a different TV angle each time (behind-the-net doesn't work for the keeper - he's in the way)
        int lastStyle = resultCamStyle;
        resultCamStyle = Random.Range(0, 3);
        if (resultCamStyle == lastStyle) resultCamStyle = (resultCamStyle + 1) % 3;
        if (resultFocus == keeper && resultCamStyle == 1) resultCamStyle = 2;
        resultFov = baseFov > 0f ? baseFov : 45f;
        if (outcome == Outcome.Saved && castMode) resultTimer = resultTotal = 4.2f;
        replayPending = goal || outcome == Outcome.Saved || outcome == Outcome.Post;
        replayOutcome = outcome;
        CommentateOutcome(outcome);
        // remember where the human keeper likes to go (the CPU kicker uses it)
        if (!ShooterIsHuman && KeeperIsHuman && !tutorialActive)
        {
            int sg = 0;
            if (userDived && keeperTarget.x > 0.9f) sg = 1;
            else if (userDived && keeperTarget.x < -0.9f) sg = -1;
            diveHist.Add(sg);
            if (diveHist.Count > 8) diveHist.RemoveAt(0);
            SaveDiveHist();
        }

        // the crowd's "ooooh" for the near misses
        bool nearMiss = outcome == Outcome.Post || ((outcome == Outcome.Wide || outcome == Outcome.Over) && crossed
                        && Mathf.Abs(lastCross.x) < GoalHalfWidth + 1.3f && lastCross.y < GoalHeight + 1.1f);
        if (nearMiss) PlaySound(oohSound, 1f);

        // feel it: rumble on the pad of whoever it was good for
        if (goal && ShooterIsHuman) { Rumble(ShooterPad(), 0.5f, 0.9f, 0.35f); Vibrate(120); }
        else if (outcome == Outcome.Saved && KeeperIsHuman) { Rumble(KeeperPad(), 0.9f, 0.4f, 0.3f); Vibrate(120); }
        else if (outcome == Outcome.Post) Rumble(ShooterIsHuman ? ShooterPad() : KeeperPad(), 0.7f, 0.2f, 0.18f);
        if (pendingRattle && !goal && hud != null) { hud.ShowCaption("THE MIND GAMES WORKED! HE WAS RATTLED!"); Achieve("MindGames"); }
        pendingRattle = false;

        // kick feel: shake + a moment of slow motion on goals, a smaller one on saves
        if (goal) { Shake(lastTopBins ? 0.8f : 0.45f); SlowMo(lastTopBins ? 0.3f : 0.2f); }
        else if (outcome == Outcome.Saved) { Shake(0.3f); SlowMo(0.15f); }

        // bonus stamps
        if (goal && hud != null)
        {
            if (lastTopBins) { hud.ShowBonus("TOP BINS!", new Color(1f, 0.8f, 0.2f)); Commentate("TOP BINS! RIGHT IN THE CORNER!", commGoal); }
            else if (shotChip) { hud.ShowBonus("PANENKA!", new Color(0.5f, 0.95f, 1f)); Commentate("A CHEEKY PANENKA! UNBELIEVABLE NERVE!", commGoal); }
            else if (shotPowerful) hud.ShowBonus("ROCKET!", new Color(1f, 0.4f, 0.25f));
        }

        // career stats (your own kicks in 1 player and cup mode; player 1 in 2 player mode)
        if (tutorialActive) { replayPending = false; resultTimer = resultTotal = Mathf.Min(resultTimer, 3f); }
        else if (side == 0)
        {
            if (goal && Progress.Get("Goals") == 0 && hud != null)
            {
                // the very first goal you ever score gets a bit of extra fuss
                SlowMo(0.5f);
                Shake(0.6f);
                hud.ShowBonus("FIRST GOAL!", new Color(1f, 0.8f, 0.2f));
                Commentate("THERE IT IS! " + playerName + "'S FIRST EVER TOPBINS GOAL!", commGoal);
            }
            if (goal)
            {
                Achieve("FirstGoal");
                if (lastTopBins) Achieve("TopBins");
                if (shotChip) Achieve("Panenka");
                if (shotPowerful) Achieve("Rocket");
                if (shots[0] > shotsPerSide) Achieve("SuddenGoal");
                if (shotChip && Progress.matchPanenkas + 1 >= 3) Achieve("Maestro");
            }
            Progress.RecordShot(goal, goal && lastTopBins, goal && shotChip, goal && shotPowerful);
            if (goal && lastTopBins) Progress.matchTopBins++;
            if (goal && shotChip) Progress.matchPanenkas++;
            if (goal && shotPowerful) Progress.matchPowerGoals++;
            if (!goal) Progress.matchMisses++;
        }
        else if (!twoPlayer)
        {
            Progress.RecordKeeper(outcome == Outcome.Saved);
            if (outcome == Outcome.Saved) { Achieve("Save"); if (shots[1] > shotsPerSide) Achieve("SuddenSave"); }
            if (outcome == Outcome.Saved) Progress.matchSaves++;
        }
        messagePop = 0f;
        if (hud != null)
        {
            if (good) hud.Flash(new Color(1f, 0.93f, 0.6f), 0.6f);
            else hud.Flash(new Color(1f, 0.25f, 0.2f), 0.28f);
        }
        if (good) CrowdSwell(!goal && saveCheer != null ? saveCheer : goalCheer, 4.5f, 0.9f);
        else CrowdSwell(reactionCheer, 2.5f, 0.6f);
        if (goal && ShooterIsHuman && !tutorialActive) PlaySound(goalHornSound, 0.55f);   // stadium goal horn
        if (Stadium.Instance != null)
        {
            if (good) Stadium.Instance.Cheer();
            else Stadium.Instance.Groan();
            if (goal) Stadium.Instance.FlashScoreboard(lastTopBins ? "TOP BINS!" : "GOAL!", new Color(1f, 0.85f, 0.2f));
            else if (outcome == Outcome.Saved) Stadium.Instance.FlashScoreboard("SAVED!", new Color(0.45f, 0.9f, 1f));
            else Stadium.Instance.FlashScoreboard("MISSED!", new Color(1f, 0.4f, 0.35f));
        }
    }

    string PickState(string[] options)
    {
        if (options == null || options.Length == 0) return "Idle";
        return options[Random.Range(0, options.Length)];
    }

    void NextKick()
    {
        if (tutorialActive) { TutorialNext(); return; }
        if (MatchDecided(out humanWon))
        {
            EndMatch();
            return;
        }
        humanKicking = freeKicks ? true : keeperChallenge ? false : shots[0] <= shots[1];
        SetKicker(humanKicking);
        ResetBall();
        if (hud == null) return;
        bool sudden = shots[0] >= shotsPerSide && shots[1] >= shotsPerSide;
        if (sudden && !suddenAnnounced)
        {
            suddenAnnounced = true;
            Commentate("IT'S SUDDEN DEATH! NEXT MISS COULD BE FATAL!", commSudden);
        }
        if (twoPlayer) hud.PlayTitle(sudden ? "SUDDEN DEATH" : ShooterName + " TO SHOOT", KeeperName + " IN GOAL");
        else if (!humanKicking) hud.PlayTitle("SAVE IT!", KeeperKeysText());
        else if (sudden) hud.PlayTitle("SUDDEN DEATH", "");
    }

    void ResetBall()
    {
        if (!rb.isKinematic)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
        rb.isKinematic = true;
        // move the physics body too: the ball is interpolated, so moving only the transform can get undone
        // penalty spot, or a new free kick spot (with a wall) in the free kick challenge
        spotPos = (freeKicks && matchRunning) ? PickFreeKickSpot() : Vector3.zero;
        PlaceWall(freeKicks && matchRunning);
        wallHit = false;
        Vector3 spot = spotPos + new Vector3(0f, BallDiameter * 0.5f, 0f);
        rb.position = spot;
        rb.rotation = Quaternion.identity;
        ball.position = spot;
        ball.rotation = Quaternion.identity;
        if (playerAnim != null)
        {
            player.position = playerHome;
            AlignShooter(new Vector3(0f, 1f, GoalZ), true);
            player.rotation = Quaternion.identity;
            playerAnim.CrossFadeInFixedTime("Idle", 0.25f);
        }
        else
        {
            player.position = PlayerStart;
            player.rotation = Quaternion.LookRotation(new Vector3(0f, 0f, 1f));
            kickLeg.localRotation = Quaternion.identity;
            otherLeg.localRotation = Quaternion.identity;
        }
        if (keeperAnim != null)
        {
            keeperAnim.speed = 1f;
            keeperAnim.CrossFadeInFixedTime(castMode ? "KeeperIdle" : "Idle", 0.3f);
        }
        keeperDiveStarted = false;
        keeperClock = -1f;
        keeperHit = false;
        userDived = false;
        if (kicks == 0 && state != State.Menu) PlaySound(whistleSound, 0.7f);
        else if (state != State.Menu) PlaySound(whistleShortSound != null ? whistleShortSound : whistleSound, 0.5f);   // the ref blows before every kick

        messageText.text = "";
        messagePop = 99f;
        StartIntro();
        keeperShuffleX = 0f;
        PlanKeeperTrick();
        if (ptrSource == PtrPad && aimRect.width > 0f) padCursor = aimRect.center;   // gamepad aim starts in the middle of the goal
        ballScored = false;
        shotChip = false;
        shotPowerful = false;
        netPunch = 1f;
        if (trail != null) { trail.emitting = false; trail.Clear(); }
        // nerves: sudden death, or the kick that could decide the match
        bool suddenNow = shots[0] >= shotsPerSide && shots[1] >= shotsPerSide;
        bool decisive = humanKicking && shots[0] == shotsPerSide - 1;
        pressure = suddenNow ? 1f : (decisive ? 0.5f : 0f);
        if (ShooterIsHuman)
        {
            if (twoPlayer)
                hintText.text = ShooterName + ":  " + ShootHelp() + "        " + KeeperName + " (keeper):  " + KeeperKeysText();
            else
                hintText.text = (freeKicks ? "FREE KICK!  Bend it round the wall or lift it over.   " : "") + ShootHelp();
            curve = 0f;
            curveAccel = 0f;
        }
        else
        {
            hintText.text = cpuName + " is shooting!   " + KeeperKeysText();
            PlanCpuShot();
            cpuWait = Random.Range(1.6f, 2.6f);
            aimPoint = cpuAim;
            diveTarget = new Vector3(0f, 1.1f, GoalZ);
        }
        reticle.enabled = true;
        power = 0f;
        UpdatePowerBar();
        RefreshHud();
        state = State.Aiming;
    }

    // camera swoops in from a high wide angle before each kick (longer for the first one)
    const float FaceCamDur = 1.6f;
    float faceClock = 99f;

    void StartIntro()
    {
        // face close-up: the first kick for each side, sudden death, and now and then otherwise
        bool suddenNow = shots[0] >= shotsPerSide && shots[1] >= shotsPerSide;
        faceClock = (playerAnim != null && !tutorialActive && (kicks < 2 || suddenNow || Random.value < 0.3f)) ? 0f : 99f;
        introClock = 0f;
        introDur = kicks == 0 ? 2.8f : 1.5f;
        Vector3[] starts =
        {
            new Vector3(-16f, 9f, -17f), new Vector3(15f, 6f, -14f), new Vector3(0f, 12f, -22f)
        };
        introStart = starts[kicks % starts.Length];
    }

    void Paint(GameObject g, Color c)
    {
        Renderer r = g.GetComponent<Renderer>();
        if (baseMaterial == null) baseMaterial = r.sharedMaterial;
        r.sharedMaterial = GetMat(c);
    }

    Material GetMat(Color c)
    {
        if (MaterialHook != null) return MaterialHook(c);
        Material m;
        if (!materials.TryGetValue(c, out m))
        {
            m = new Material(baseMaterial);
            m.color = c;
            materials[c] = m;
        }
        return m;
    }

    GameObject Part(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Color color, bool collider, Transform parent)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.position = pos;
        g.transform.localScale = scale;
        Paint(g, color);
        if (!collider) Kill(g.GetComponent<Collider>());
        return g;
    }

    // ==================================================================
    // PHYSICS + CAMERA
    // ==================================================================
    void FixedUpdate()
    {
        if (state == State.Replay) return;
        if (keeperRb != null)
        {
            keeperRb.MovePosition(keeperPos);
            keeperRb.MoveRotation(keeperRot);
        }
        if (rb == null || rb.isKinematic) return;
        if (state != State.Flying && state != State.Result) return;
        KeepBallInNet();
        if (state == State.Flying && curveAccel != 0f && ball.position.z < GoalZ)
            rb.AddForce(new Vector3(curveAccel, 0f, 0f), ForceMode.Acceleration);
        // rolling resistance: grass slows a rolling ball down
        if (ball.position.y < BallDiameter * 0.5f + 0.03f)
        {
            Vector3 v = rb.linearVelocity;
            if (Mathf.Abs(v.y) < 0.5f)
            {
                Vector3 h = new Vector3(v.x, 0f, v.z);
                float mag = h.magnitude;
                if (mag > 0.01f)
                {
                    float nm = Mathf.Max(0f, mag - GroundDecel * Time.fixedDeltaTime);
                    h *= nm / mag;
                    rb.linearVelocity = new Vector3(h.x, v.y, h.z);
                }
            }
        }
    }

    void LateUpdate()
    {
        ApplyKeeperArms();
        LateCamera();
        ApplyShake();
        UpdateCameraLook();
    }

    void ApplyShake()
    {
        if (cam == null || shakeAmp < 0.001f) return;
        cam.transform.position += Random.insideUnitSphere * shakeAmp * 0.12f;
    }

    // post-goal camera: 0 low hero orbit, 1 behind the net (long lens), 2 crane shot from the stands
    int resultCamStyle;
    float baseFov = -1f, resultFov = 45f;

    void LateCamera()
    {
        if (cam == null || ball == null) return;
        if (baseFov < 0f) baseFov = cam.fieldOfView;
        float fovWant = (state == State.Result && resultTotal - resultTimer > 1.1f) ? resultFov : baseFov;
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, fovWant, 1f - Mathf.Exp(-5f * Time.deltaTime));
        RecordFrame();
        if (state == State.Menu && reelOn)
        {
            cam.fieldOfView = baseFov;
            ReplayCamera();
            return;
        }
        if (state == State.Replay)
        {
            cam.fieldOfView = baseFov;
            ReplayCamera();
            return;
        }
        if (state == State.WalkOut && player != null)
        {
            // tracking shot alongside the players as they walk out
            Vector3 wp = player.position;
            Vector3 wpos = wp + new Vector3(1.7f, 1.45f, 4.3f);   // walking backwards in front of him, like a TV steadicam
            Vector3 wlook = wp + new Vector3(0.2f, 1.15f, 0f);
            float wk = 1f - Mathf.Exp(-3f * Time.deltaTime);
            cam.transform.position = Vector3.Lerp(cam.transform.position, wpos, wk);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, Quaternion.LookRotation(wlook - cam.transform.position), wk * 1.5f);
            return;
        }
        Vector3 pos, look;
        float follow;
        float t = Time.time;
        Vector3 b = ball.position;
        Vector3 camAim = ShooterIsHuman ? aimPoint : diveTarget;   // never let the camera give away where the CPU is aiming

        switch (state)
        {
            case State.Menu:
            {
                // slow flyover behind the penalty spot while the menu is open
                float a = Mathf.Sin(t * 0.12f) * 1.0f;
                pos = new Vector3(Mathf.Sin(a) * 11f, 2.2f + Mathf.Sin(t * 0.3f) * 0.5f, 4.5f - Mathf.Cos(a) * 11f);
                look = new Vector3(0f, 1.4f, 6f);
                follow = 2f;
                break;
            }
            case State.Aiming:
            case State.Finished:
                // gentle drifting camera so the scene never feels frozen
                pos = CamHomeNow + new Vector3(Mathf.Sin(t * 0.45f) * 0.35f, Mathf.Sin(t * 0.7f) * 0.06f, Mathf.Sin(t * 0.3f) * 0.15f);
                look = Vector3.Lerp(CamHomeLook, camAim, 0.25f);
                follow = 2.5f;
                break;
            case State.Charging:
                // slow push-in while the power builds, for tension
                pos = CamHomeNow + (SpotDir * 1.1f - Vector3.up * 0.2f) * Mathf.Clamp01(chargeClock * 0.9f);
                look = Vector3.Lerp(CamHomeLook, camAim, 0.45f);
                follow = 3f;
                break;
            case State.RunUp:
                pos = CamHomeNow + SpotDir * 1.3f - Vector3.up * 0.25f;
                look = Vector3.Lerp(CamHomeLook, camAim, 0.5f);
                follow = 3f;
                break;
            case State.Flying:
                // chase the ball, but stop before the goal
                pos = new Vector3(b.x * 0.5f, 1.5f + b.y * 0.2f, Mathf.Min(b.z - 4.5f, GoalZ - 6f));
                look = Vector3.Lerp(b, new Vector3(0f, 1.2f, GoalZ), 0.35f);
                follow = 5f;
                break;
            default: // Result
                float shown = resultTotal - resultTimer;
                if (playerAnim != null && shown > 1.1f)
                {
                    // cut to the player so you can see the celebration / disappointment
                    // low "hero" angle with a slow orbit: the ad boards sit down at knee height behind him
                    Transform focus = resultFocus != null ? resultFocus : player;
                    Vector3 pp = focus.position;
                    float since = shown - 1.1f;
                    if (resultCamStyle == 1)
                    {
                        // from behind the net, long lens, like the TV camera behind the goal
                        pos = new Vector3(Mathf.Clamp(pp.x * 0.3f, -2f, 2f) + 1.2f, 1.55f + since * 0.05f, NetBackZ + 0.9f);
                        look = pp + new Vector3(0f, 1.15f, 0f);
                        resultFov = 17f;
                        follow = since < 0.15f ? 60f : 2f;   // hard cut, then hold steady
                    }
                    else if (resultCamStyle == 2)
                    {
                        // crane shot from the stands, sinking slowly towards him
                        float side = pp.x >= 0f ? 1f : -1f;
                        pos = pp + new Vector3(side * 9f, Mathf.Max(2.2f, 6.5f - since * 1.1f), -5.5f + since * 0.6f);
                        look = pp + new Vector3(0f, 1.0f, 0f);
                        resultFov = 30f;
                        follow = since < 0.15f ? 60f : 2.2f;
                    }
                    else
                    {
                        float orbit = 0.35f + since * 0.12f;
                        pos = pp + (focus.forward * Mathf.Cos(orbit) + focus.right * Mathf.Sin(orbit)) * 3.4f + Vector3.up * 0.5f;
                        look = pp + new Vector3(0f, 1.2f, 0f);
                        resultFov = baseFov;
                        follow = 3.5f;
                    }
                    // handheld TV feel: a slow, small wander
                    float tn = Time.time * 0.7f;
                    pos += new Vector3(Mathf.PerlinNoise(tn, 3.1f) - 0.5f, Mathf.PerlinNoise(5.2f, tn) - 0.5f, 0f) * 0.1f;
                    look += new Vector3(Mathf.PerlinNoise(tn * 1.3f, 7.7f) - 0.5f, Mathf.PerlinNoise(9.4f, tn * 1.3f) - 0.5f, 0f) * 0.14f;
                }
                else
                {
                    pos = new Vector3(Mathf.Clamp(b.x, -3f, 3f) * 0.4f, 1.7f, GoalZ - 7.5f);
                    look = new Vector3(Mathf.Clamp(b.x, -4f, 4f) * 0.7f, 1.0f, GoalZ + 0.5f);
                    follow = 2.2f;
                }
                break;
        }

        // TV close-up of the kicker's face before some kicks, then a cut to the usual shot
        if (state == State.Aiming && faceClock < FaceCamDur && playerAnim != null)
        {
            Transform head = playerAnim.GetBoneTransform(HumanBodyBones.Head);
            if (head != null)
            {
                faceClock += Time.deltaTime;
                Vector3 hp = head.position + Vector3.up * 0.04f;
                Vector3 f = player.forward; f.y = 0f;
                if (f.sqrMagnitude < 0.001f) f = Vector3.forward;
                f.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, f);
                Vector3 cpos = hp + f * (1.1f - faceClock * 0.1f) + side * 0.28f - Vector3.up * 0.06f;   // slow push-in
                cam.transform.position = cpos;
                cam.transform.rotation = Quaternion.LookRotation(hp - cpos);
                return;
            }
            faceClock = 99f;
        }

        if (state == State.Aiming && introClock < introDur)
        {
            introClock += Time.deltaTime;
            float u = Mathf.Clamp01(introClock / introDur);
            float e = u * u * (3f - 2f * u);
            Vector3 introLook = Vector3.Lerp(new Vector3(0f, 1.5f, 7f), look, e);
            cam.transform.position = Vector3.Lerp(introStart, pos, e);
            Vector3 id = introLook - cam.transform.position;
            if (id.sqrMagnitude > 0.0001f) cam.transform.rotation = Quaternion.LookRotation(id);
            return;
        }

        float k = 1f - Mathf.Exp(-follow * Time.deltaTime);
        cam.transform.position = Vector3.Lerp(cam.transform.position, pos, k);
        Vector3 dir = look - cam.transform.position;
        if (dir.sqrMagnitude > 0.0001f)
        {
            Quaternion want = Quaternion.LookRotation(dir);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, want, Mathf.Clamp01(k * 1.5f));
        }
    }

    // ==================================================================
    // BUILDING THE WORLD
    // ==================================================================
    void BuildPlayer()
    {
        Color shirt = new Color(0.1f, 0.35f, 0.9f);
        Color shorts = new Color(0.95f, 0.95f, 0.95f);
        Color skin = new Color(0.8f, 0.6f, 0.45f);
        Color socks = new Color(0.1f, 0.35f, 0.9f);

        Transform existing = FindRoot("Player");
        if (existing != null)
        {
            player = existing;
            kickLeg = player.Find("LegR");
            otherLeg = player.Find("LegL");
            playerAnim = player.GetComponentInChildren<Animator>();
            playerHome = player.position;
            playerHuman = player;
            animHuman = playerAnim;
            Transform rv = FindRoot("Rival");
            if (rv != null)
            {
                rival = rv;
                animRival = rv.GetComponentInChildren<Animator>();
            }
            return;
        }

        player = new GameObject("Player").transform;
        player.position = PlayerStart;

        Part(PrimitiveType.Capsule, "Torso", new Vector3(0f, 1.3f, 0f), new Vector3(0.42f, 0.38f, 0.3f), shirt, false, player).transform.localPosition = new Vector3(0f, 1.3f, 0f);
        Part(PrimitiveType.Sphere, "Head", new Vector3(0f, 1.82f, 0f), new Vector3(0.24f, 0.26f, 0.24f), skin, false, player).transform.localPosition = new Vector3(0f, 1.82f, 0f);

        kickLeg = MakeLeg("LegR", 0.12f, shorts, socks);
        otherLeg = MakeLeg("LegL", -0.12f, shorts, socks);
        playerHuman = player;
    }

    Transform MakeLeg(string name, float x, Color upper, Color lower)
    {
        Transform pivot = new GameObject(name).transform;
        pivot.SetParent(player, false);
        pivot.localPosition = new Vector3(x, 0.9f, 0f);
        GameObject thigh = Part(PrimitiveType.Capsule, "Thigh", Vector3.zero, new Vector3(0.18f, 0.22f, 0.18f), upper, false, pivot);
        thigh.transform.localPosition = new Vector3(0f, -0.2f, 0f);
        GameObject shin = Part(PrimitiveType.Capsule, "Shin", Vector3.zero, new Vector3(0.15f, 0.24f, 0.15f), lower, false, pivot);
        shin.transform.localPosition = new Vector3(0f, -0.65f, 0f);
        return pivot;
    }

    // ==================================================================
    // NET (ripples when the ball pushes into it)
    // ==================================================================
    void BuildNet(Transform parent, Color color)
    {
        int n = NetCols * NetRows;
        netDisp = new float[n];
        netVel = new float[n];
        netBase = new Vector2[n];
        netBaseZ = new float[n];
        for (int r = 0; r < NetRows; r++)
            for (int c = 0; c < NetCols; c++)
            {
                float u = c / (float)(NetCols - 1), v = r / (float)(NetRows - 1);
                // a real net hangs: the top is a little lower than the crossbar, the middle bellies backwards
                // and the bottom is pegged out further back
                netBase[r * NetCols + c] = new Vector2(Mathf.Lerp(-GoalHalfWidth, GoalHalfWidth, u), v * (GoalHeight - NetSag));
                netBaseZ[r * NetCols + c] = NetBackZ + 0.16f * Mathf.Sin(u * Mathf.PI) * Mathf.Sin(v * Mathf.PI) + 0.25f * (1f - v);
            }

        List<int> ea = new List<int>();
        List<int> eb = new List<int>();
        for (int r = 0; r < NetRows; r++)
        {
            for (int c = 0; c < NetCols; c++)
            {
                int i = r * NetCols + c;
                if (c < NetCols - 1) { ea.Add(i); eb.Add(i + 1); }
                if (r < NetRows - 1) { ea.Add(i); eb.Add(i + NetCols); }
            }
        }
        netEdgeA = ea.ToArray();
        netEdgeB = eb.ToArray();
        int edges = netEdgeA.Length;

        netPerp = new Vector2[edges];
        netVerts = new Vector3[edges * 4];
        Vector3[] normals = new Vector3[edges * 4];
        int[] tris = new int[edges * 12];
        for (int e = 0; e < edges; e++)
        {
            Vector2 d = (netBase[netEdgeB[e]] - netBase[netEdgeA[e]]).normalized;
            netPerp[e] = new Vector2(-d.y, d.x) * 0.008f;
            int v = e * 4;
            int t = e * 12;
            // both windings so the net is visible from the front and the back
            tris[t + 0] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
            tris[t + 3] = v + 2; tris[t + 4] = v + 1; tris[t + 5] = v + 3;
            tris[t + 6] = v + 2; tris[t + 7] = v + 1; tris[t + 8] = v;
            tris[t + 9] = v + 3; tris[t + 10] = v + 1; tris[t + 11] = v + 2;
            normals[v] = normals[v + 1] = normals[v + 2] = normals[v + 3] = new Vector3(0f, 0f, -1f);
        }

        netMesh = new Mesh();
        netMesh.name = "NetMesh";
        netMesh.MarkDynamic();
        WriteNetVertices();
        netMesh.vertices = netVerts;
        netMesh.normals = normals;
        netMesh.triangles = tris;
        netMesh.bounds = new Bounds(new Vector3(0f, 1.2f, NetBackZ + 0.5f), new Vector3(9f, 4f, 3f));

        Transform oldNet = parent.Find("Net");
        if (oldNet != null)
        {
            oldNet.GetComponent<MeshFilter>().sharedMesh = netMesh;   // live copy used while playing
            return;
        }

        GameObject go = new GameObject("Net");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = netMesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GetMat(color);
    }

    void WriteNetVertices()
    {
        for (int e = 0; e < netEdgeA.Length; e++)
        {
            int a = netEdgeA[e], b = netEdgeB[e];
            Vector3 pa = new Vector3(netBase[a].x, netBase[a].y, netBaseZ[a] + netDisp[a]);
            Vector3 pb = new Vector3(netBase[b].x, netBase[b].y, netBaseZ[b] + netDisp[b]);
            Vector3 p = new Vector3(netPerp[e].x, netPerp[e].y, 0f);
            int v = e * 4;
            netVerts[v] = pa + p;
            netVerts[v + 1] = pa - p;
            netVerts[v + 2] = pb + p;
            netVerts[v + 3] = pb - p;
        }
    }

    bool NetEdgeNode(int r, int c)
    {
        return r == 0 || r == NetRows - 1 || c == 0 || c == NetCols - 1;
    }

    void UpdateNet(float dt)
    {
        if (netMesh == null || dt <= 0f) return;
        dt = Mathf.Min(dt, 0.033f);

        // the ball pushes the net back where it touches it
        if (ball != null)
        {
            Vector3 b = ball.position;
            float front = b.z + BallDiameter * 0.5f - NetBackZ;
            if (front > 0f)
            {
                const float reach = 1.4f;
                bool firstTouch = !netTouched;
                netTouched = true;
                for (int r = 1; r < NetRows - 1; r++)
                {
                    for (int c = 1; c < NetCols - 1; c++)
                    {
                        int i = r * NetCols + c;
                        float dist = Vector2.Distance(netBase[i], new Vector2(b.x, b.y));
                        if (dist >= reach) continue;
                        float f = 0.5f + 0.5f * Mathf.Cos(dist / reach * Mathf.PI);
                        float target = front * f * 1.4f * netPunch;
                        if (target > netDisp[i]) { netDisp[i] = target; netVel[i] = 0f; }
                        if (firstTouch) netVel[i] += f * Mathf.Min(rb.linearVelocity.magnitude, 30f) * 0.48f * netPunch;   // impact burst (bigger ripple)
                    }
                }
            }
        }

        // wave motion: each point is pulled toward the average of its neighbours
        const float stiffness = 380f;
        const float damping = 2.2f;
        const float anchor = 8f;
        int steps = 2;
        float h = dt / steps;
        for (int s = 0; s < steps; s++)
        {
            for (int r = 1; r < NetRows - 1; r++)
            {
                for (int c = 1; c < NetCols - 1; c++)
                {
                    int i = r * NetCols + c;
                    float avg = (netDisp[i - 1] + netDisp[i + 1] + netDisp[i - NetCols] + netDisp[i + NetCols]) * 0.25f;
                    float acc = stiffness * (avg - netDisp[i]) - anchor * netDisp[i] - damping * netVel[i];
                    netVel[i] += acc * h;
                }
            }
            for (int r = 1; r < NetRows - 1; r++)
                for (int c = 1; c < NetCols - 1; c++)
                {
                    int i = r * NetCols + c;
                    netDisp[i] += netVel[i] * h;
                }
        }

        WriteNetVertices();
        netMesh.vertices = netVerts;
    }

    // ==================================================================
    // GOALKEEPER
    // ==================================================================
    void BuildKeeper()
    {
        Color shirt = new Color(1f, 0.55f, 0.1f);
        Color shorts = new Color(0.1f, 0.1f, 0.12f);
        Color skin = new Color(0.8f, 0.6f, 0.45f);
        Color gloves = new Color(0.6f, 1f, 0.2f);

        // two full characters in the scene: the one that is not shooting stands in goal
        if (playerHuman != null && rival != null && animHuman != null && animRival != null)
        {
            castMode = true;
            Transform oldKeeper = FindRoot("Keeper");
            if (oldKeeper != null) oldKeeper.gameObject.SetActive(false);
            return;
        }

        Transform existing = FindRoot("Keeper");
        if (existing != null)
        {
            keeper = existing;
            keeperRb = keeper.GetComponent<Rigidbody>();
            armL = keeper.Find("KeeperArmL");
            armR = keeper.Find("KeeperArmR");
            keeperAnim = keeper.GetComponentInChildren<Animator>();
            return;
        }

        keeper = new GameObject("Keeper").transform;
        keeper.position = new Vector3(0f, 0f, KeeperZ);
        keeperRb = keeper.gameObject.AddComponent<Rigidbody>();
        keeperRb.isKinematic = true;

        PhysicsMaterial km = new PhysicsMaterial("Keeper");
        km.bounciness = 0.3f;
        km.dynamicFriction = 0.4f;
        km = Persist(km);

        // body collider (invisible)
        GameObject body = new GameObject("KeeperBody");
        body.transform.SetParent(keeper, false);
        CapsuleCollider bc = body.AddComponent<CapsuleCollider>();
        bc.radius = 0.3f;
        bc.height = 1.8f;
        bc.center = new Vector3(0f, 0.9f, 0f);
        bc.sharedMaterial = km;

        Part(PrimitiveType.Capsule, "Torso", Vector3.zero, new Vector3(0.45f, 0.38f, 0.3f), shirt, false, keeper).transform.localPosition = new Vector3(0f, 1.3f, 0f);
        Part(PrimitiveType.Sphere, "Head", Vector3.zero, new Vector3(0.24f, 0.26f, 0.24f), skin, false, keeper).transform.localPosition = new Vector3(0f, 1.82f, 0f);
        Part(PrimitiveType.Capsule, "LegL", Vector3.zero, new Vector3(0.17f, 0.45f, 0.17f), shorts, false, keeper).transform.localPosition = new Vector3(-0.12f, 0.45f, 0f);
        Part(PrimitiveType.Capsule, "LegR", Vector3.zero, new Vector3(0.17f, 0.45f, 0.17f), shorts, false, keeper).transform.localPosition = new Vector3(0.12f, 0.45f, 0f);

        armL = MakeArm("KeeperArmL", -0.3f, shirt, gloves, km);
        armR = MakeArm("KeeperArmR", 0.3f, shirt, gloves, km);
    }

    Transform MakeArm(string name, float x, Color sleeve, Color glove, PhysicsMaterial mat)
    {
        Transform pivot = new GameObject(name).transform;
        pivot.SetParent(keeper, false);
        pivot.localPosition = new Vector3(x, 1.55f, 0f);

        CapsuleCollider cc = pivot.gameObject.AddComponent<CapsuleCollider>();
        cc.radius = 0.12f;
        cc.height = 0.9f;
        cc.center = new Vector3(0f, -0.4f, 0f);
        cc.sharedMaterial = mat;

        Part(PrimitiveType.Capsule, "Arm", Vector3.zero, new Vector3(0.14f, 0.3f, 0.14f), sleeve, false, pivot).transform.localPosition = new Vector3(0f, -0.3f, 0f);
        Part(PrimitiveType.Sphere, "Glove", Vector3.zero, new Vector3(0.22f, 0.22f, 0.22f), glove, false, pivot).transform.localPosition = new Vector3(0f, -0.68f, 0f);
        return pivot;
    }

    // Called the moment the ball is struck: the keeper commits to a dive.
    void KeeperDecide(Vector3 shotTarget)
    {
        keeperStartX = keeperPos.x;
        keeperClock = 0f;
        keeperDiveStarted = false;

        float read = ReadChance[Diff];
        float react = Reaction[Diff];
        bool allowCentre = true;
        switch (keeperStyle)
        {
            case Progress.Keeper.EarlyDiver: read *= 0.85f; react = 0f; allowCentre = false; break;   // goes before he sees it
            case Progress.Keeper.StaysBig: read *= 1.05f; react += 0.04f; break;
            case Progress.Keeper.ShotStopper: read = Mathf.Min(0.95f, read + 0.2f); react += 0.08f; break;
            case Progress.Keeper.Gambler: read = 0f; allowCentre = false; break;
        }
        if (shotPowerful) { read *= 0.6f; react += 0.08f; }   // a rocket is hard to read
        // the run-up: a stutter makes early movers commit, a jab gives less time, a long run is easy to read
        if (runStyle == RunStutter)
        {
            if (keeperStyle == Progress.Keeper.EarlyDiver || keeperStyle == Progress.Keeper.Gambler) { read *= 0.4f; react = 0f; }
            else read *= 0.85f;
        }
        else if (runStyle == RunJab) react += 0.07f;
        else if (runStyle == RunLong) read = Mathf.Min(0.95f, read + 0.1f);

        bool reads = Random.value < read;
        if (reads && !(keeperStyle == Progress.Keeper.EarlyDiver && Mathf.Abs(shotTarget.x) < 1.2f))
        {
            // goes to where the ball is really heading, after a short reaction delay
            keeperDelay = react;
            float tx = Mathf.Clamp(shotTarget.x, -3.3f, 3.3f);
            if (keeperStyle == Progress.Keeper.StaysBig && Mathf.Abs(tx) < 1.6f) tx *= 0.3f;   // stands tall instead of diving
            keeperTarget = new Vector3(tx, Mathf.Clamp(shotTarget.y, 0.3f, 2.3f), 0f);
        }
        else
        {
            // guesses: commits straight away to a random spot (some keepers never stay central)
            keeperDelay = 0.05f;
            float x = 0f;
            float centreChance = keeperStyle == Progress.Keeper.StaysBig ? 0.35f : 0.15f;
            if (!allowCentre || Random.value > centreChance) x = (Random.value < 0.5f ? -1f : 1f) * Random.Range(1.2f, 3.2f);
            // he edged to one side before the kick: an honest tell, or a bluff to make you shoot the other way
            if (keeperTrick == 2 && keeperLean != 0f)
                x = (leanHonest ? Mathf.Sign(keeperLean) : -Mathf.Sign(keeperLean)) * Random.Range(1.4f, 3.2f);
            keeperTarget = new Vector3(x, Random.Range(0.4f, 2.0f), 0f);
        }
    }

    // Animated keeper: stays on his spot; the dive animation carries his body sideways.
    void UpdateKeeperAnimated()
    {
        keeperPos = new Vector3(keeperShuffleX, keeperClock < 0f ? keeperBob : 0f, KeeperZ);
        keeperRot = Quaternion.Euler(0f, 180f, 0f);
        keeper.position = keeperPos;
        keeper.rotation = keeperRot;

        if (keeperClock < 0f) return;
        keeperClock += Time.deltaTime;
        if (!keeperDiveStarted && keeperClock >= keeperDelay)
        {
            keeperDiveStarted = true;
            StartKeeperDive();
        }
    }

    void StartKeeperDive()
    {
        float dx = keeperTarget.x - keeperShuffleX;   // relative to where he is standing
        float dy = keeperTarget.y;
        string clip;
        float skip = DiveSkip;
        float speed = DiveSpeed;
        // the keeper faces the player, so world +x is the keeper's LEFT
        bool left = dx > 0f;
        if (SwapKeeperSides) left = !left;
        if (Mathf.Abs(dx) < 0.9f)
        {
            // straight at him: scoop it up low, catch / block it at chest height, jump for high ones
            clip = "Jump";
            skip = 0.25f;
            if (dy < 0.6f && HasKeeperState("KeeperScoop")) { clip = "KeeperScoop"; skip = 0.1f; speed = 1.3f; }
            else if (dy < 1.6f)
            {
                bool c = HasKeeperState("KeeperCatch"), b = HasKeeperState("KeeperBodyBlock");
                if (c && b) clip = Random.value < 0.5f ? "KeeperCatch" : "KeeperBodyBlock";
                else if (c) clip = "KeeperCatch";
                else if (b) clip = "KeeperBodyBlock";
                if (clip != "Jump") { skip = 0.1f; speed = 1.3f; }
            }
        }
        else if (Mathf.Abs(dx) < 2.0f && dy < 1.6f && HasKeeperState(left ? "KeeperSaveLeft" : "KeeperSaveRight"))
            clip = left ? "KeeperSaveLeft" : "KeeperSaveRight";          // shorter dive for the ones near him
        else
            clip = left ? "DiveLeft" : "DiveRight";
        keeperAnim.speed = speed;
        keeperAnim.CrossFadeInFixedTime(clip, 0.06f, 0, skip);
        PlaySound(diveSound, clip == "Jump" ? 0.35f : 0.6f);
    }

    bool HasKeeperState(string name)
    {
        return keeperAnim != null && keeperAnim.HasState(0, Animator.StringToHash(name));
    }

    void UpdateKeeper()
    {
        if (keeper == null) return;
        if (keeperAnim != null)
        {
            UpdateKeeperAnimated();
            return;
        }
        float t = Time.time;
        float dt = Time.deltaTime;

        Vector3 pos;
        Quaternion rot;
        float armAngle;

        if (keeperClock < 0f)
        {
            // waiting on the line: small side-to-side shuffle, arms out
            pos = new Vector3(Mathf.Sin(t * 1.3f) * 0.7f, 0f, KeeperZ);
            rot = Quaternion.identity;
            armAngle = 25f + Mathf.Sin(t * 3f) * 6f;
            float k = 1f - Mathf.Exp(-8f * dt);
            keeperPos = Vector3.Lerp(keeperPos, pos, k);
            keeperRot = Quaternion.Slerp(keeperRot, rot, k);
            SetArms(Mathf.Lerp(CurrentArmAngle(), armAngle, k));
            return;
        }

        keeperClock += dt;
        float tt = keeperClock - keeperDelay;
        float p = 0f;
        if (tt > 0f)
        {
            float u = Mathf.Clamp01(tt / DiveTime[Diff]);
            p = 1f - (1f - u) * (1f - u);   // fast start, slow finish
        }

        float dx = keeperTarget.x - keeperStartX;
        float side = Mathf.Abs(dx) < 0.3f ? 0f : Mathf.Sign(dx);
        float tilt = Mathf.Clamp01(Mathf.Abs(dx) / 2.5f) * 75f;           // degrees of lean
        float tiltRad = tilt * Mathf.Deg2Rad;
        float x = Mathf.Lerp(keeperStartX, keeperTarget.x - side * 0.5f * Mathf.Sin(tiltRad), p);
        float lift = Mathf.Clamp(keeperTarget.y - 0.9f * Mathf.Cos(tiltRad), 0f, 1.3f);
        float y = lift * Mathf.Sin(p * Mathf.PI * 0.5f);

        keeperPos = new Vector3(x, y, KeeperZ);
        keeperRot = Quaternion.Euler(0f, 0f, -side * tilt * p);
        SetArms(Mathf.Lerp(25f, 155f, p));
    }

    float armAngleNow = 25f;
    float CurrentArmAngle() { return armAngleNow; }

    void SetArms(float angle)
    {
        armAngleNow = angle;
        armL.localRotation = Quaternion.Euler(0f, 0f, -angle);
        armR.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    void BuildCamera()
    {
        cam = Camera.main;
        if (cam == null)
        {
            GameObject c = new GameObject("Main Camera");
            c.tag = "MainCamera";
            cam = c.AddComponent<Camera>();
        }
        cam.transform.position = CamHome;
        cam.transform.LookAt(CamHomeLook);
        cam.fieldOfView = 45f;
    }

    void BuildPitch()
    {
        if (FindRoot("Pitch") != null) return;
        Transform root = new GameObject("Pitch").transform;
        Color grassA = new Color(0.16f, 0.45f, 0.18f);
        Color grassB = new Color(0.19f, 0.5f, 0.2f);
        Color outside = new Color(0.1f, 0.3f, 0.12f);
        Color line = new Color(0.95f, 0.95f, 0.95f);

        PhysicsMaterial grassMat = new PhysicsMaterial("Grass");
        grassMat.bounciness = 0.2f;
        grassMat.dynamicFriction = 0.6f;
        grassMat.staticFriction = 0.6f;
        grassMat = Persist(grassMat);

        // Ground (this one has the collider)
        GameObject ground = Part(PrimitiveType.Cube, "Ground", new Vector3(0f, -0.1f, 10f), new Vector3(160f, 0.2f, 160f), outside, true, root);
        ground.GetComponent<Collider>().sharedMaterial = grassMat;

        // Mowing stripes
        for (int i = 0; i < 9; i++)
        {
            float z0 = -14f + i * 3.2f;
            Color c = (i % 2 == 0) ? grassA : grassB;
            Part(PrimitiveType.Cube, "Stripe", new Vector3(0f, 0.004f, z0 + 1.6f), new Vector3(60f, 0.008f, 3.2f), c, false, root);
        }

        float y = 0.012f;
        float w = 0.12f;
        // goal line + 6-yard box + penalty box
        Part(PrimitiveType.Cube, "GoalLine", new Vector3(0f, y, GoalZ), new Vector3(60f, 0.01f, w), line, false, root);
        float six = 5.5f, sixHalf = 9.16f;
        Part(PrimitiveType.Cube, "SixFront", new Vector3(0f, y, GoalZ - six), new Vector3(sixHalf * 2f, 0.01f, w), line, false, root);
        Part(PrimitiveType.Cube, "SixL", new Vector3(-sixHalf, y, GoalZ - six * 0.5f), new Vector3(w, 0.01f, six), line, false, root);
        Part(PrimitiveType.Cube, "SixR", new Vector3(sixHalf, y, GoalZ - six * 0.5f), new Vector3(w, 0.01f, six), line, false, root);
        float pen = 16.5f, penHalf = 20.16f;
        Part(PrimitiveType.Cube, "PenFront", new Vector3(0f, y, GoalZ - pen), new Vector3(penHalf * 2f, 0.01f, w), line, false, root);
        Part(PrimitiveType.Cube, "PenL", new Vector3(-penHalf, y, GoalZ - pen * 0.5f), new Vector3(w, 0.01f, pen), line, false, root);
        Part(PrimitiveType.Cube, "PenR", new Vector3(penHalf, y, GoalZ - pen * 0.5f), new Vector3(w, 0.01f, pen), line, false, root);
        // penalty spot
        Part(PrimitiveType.Cylinder, "PenaltySpot", new Vector3(0f, y, 0f), new Vector3(0.3f, 0.005f, 0.3f), line, false, root);
    }

    void BuildGoal()
    {
        Color white = new Color(0.97f, 0.97f, 0.97f);
        Color net = new Color(0.85f, 0.85f, 0.9f);

        Transform existingGoal = FindRoot("Goal");
        if (existingGoal != null)
        {
            BuildNet(existingGoal, net);   // re-attaches the rippling net mesh
            BuildNetShell(existingGoal, net);
            ShinePosts(existingGoal);
            return;
        }
        Transform root = new GameObject("Goal").transform;

        PhysicsMaterial postMat = new PhysicsMaterial("Post");
        postMat.bounciness = 0.6f;
        postMat.dynamicFriction = 0.2f;
        postMat = Persist(postMat);

        float postX = GoalHalfWidth + PostRadius;
        float top = GoalHeight + PostRadius * 2f;

        // posts (cylinder primitive is 2 m tall, 1 m wide)
        for (int s = -1; s <= 1; s += 2)
        {
            GameObject post = Part(PrimitiveType.Cylinder, "GoalPost", new Vector3(s * postX, top * 0.5f, GoalZ), new Vector3(PostRadius * 2f, top * 0.5f, PostRadius * 2f), white, true, root);
            post.GetComponent<Collider>().sharedMaterial = postMat;
        }
        // crossbar
        GameObject bar = Part(PrimitiveType.Cylinder, "Crossbar", new Vector3(0f, GoalHeight + PostRadius, GoalZ), new Vector3(PostRadius * 2f, postX + PostRadius, PostRadius * 2f), white, true, root);
        bar.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
        bar.GetComponent<Collider>().sharedMaterial = postMat;
        ShinePosts(root);

        // the back net is a rippling mesh (see BuildNet / UpdateNet)
        float backZ = NetBackZ;
        BuildNet(root, net);
        // roof and side netting (a sagging mesh from the crossbar and posts back to the back net)
        BuildNetShell(root, net);

        // invisible net colliders that stop the ball softly
        PhysicsMaterial netMat = new PhysicsMaterial("Net");
        netMat.bounciness = 0f;
        netMat.dynamicFriction = 1f;
        netMat.bounceCombine = PhysicsMaterialCombine.Minimum;
        netMat = Persist(netMat);

        // (flush with the visible net so the ball always stays inside it; the back one sits just behind the
        //  net so the ball can still push it back a little)
        MakeNetWall("NetBack", new Vector3(0f, 1.4f, backZ + 0.55f), new Vector3(8.2f, 2.8f, 0.5f), netMat, root);
        MakeNetWall("NetLeft", new Vector3(-GoalHalfWidth - 0.25f, 1.4f, GoalZ + 1.25f), new Vector3(0.5f, 2.8f, 3.0f), netMat, root);
        MakeNetWall("NetRight", new Vector3(GoalHalfWidth + 0.25f, 1.4f, GoalZ + 1.25f), new Vector3(0.5f, 2.8f, 3.0f), netMat, root);
        MakeNetWall("NetRoof", new Vector3(0f, GoalHeight + 0.3f, GoalZ + 1.3f), new Vector3(8.2f, 0.5f, 2.9f), netMat, root);
    }

    // glossy white posts and crossbar (their own material, so nothing else turns shiny)
    void ShinePosts(Transform goalRoot)
    {
        if (Application.isPlaying) return;   // done once by the editor tool; the scene keeps it
        Material shiny = null;
        foreach (Transform t in goalRoot)
        {
            if (t.name != "GoalPost" && t.name != "Crossbar") continue;
            Renderer r = t.GetComponent<Renderer>();
            if (r == null) continue;
            if (shiny == null)
            {
                shiny = GetMat(new Color(0.985f, 0.985f, 0.99f));
                if (shiny.HasProperty("_Smoothness")) shiny.SetFloat("_Smoothness", 0.82f);
                if (shiny.HasProperty("_Metallic")) shiny.SetFloat("_Metallic", 0.05f);
            }
            r.sharedMaterial = shiny;
        }
    }

    // the roof and side nets as one sagging mesh of thin strands
    void BuildNetShell(Transform goalRoot, Color color)
    {
        List<Vector3> v = new List<Vector3>();
        List<Vector3> nrms = new List<Vector3>();
        List<int> tri = new List<int>();
        const float w = 0.007f;
        const int along = 7;                          // strands going back from the goal line
        float topBack = GoalHeight - NetSag;

        // a surface point: roof (side = 0) or a side net (side = -1 / +1); a = across, t = towards the back
        System.Func<int, float, float, Vector3> P = (side, a, t) =>
        {
            float z = Mathf.Lerp(GoalZ, NetBackZ, t);
            if (side == 0)
            {
                float x = Mathf.Lerp(-GoalHalfWidth, GoalHalfWidth, a);
                float y = Mathf.Lerp(GoalHeight, topBack, t) - 0.12f * Mathf.Sin(t * Mathf.PI) * Mathf.Sin(a * Mathf.PI);   // roof sags in the middle
                return new Vector3(x, y, z);
            }
            float top = Mathf.Lerp(GoalHeight, topBack, t);
            float yy = a * top;
            float bulge = 0.1f * Mathf.Sin(t * Mathf.PI) * Mathf.Sin(a * Mathf.PI);
            float bottomBack = 0.25f * (1f - a) * t;   // pegged out at the bottom like the back net
            return new Vector3(side * (GoalHalfWidth + bulge), yy, z + bottomBack);
        };
        System.Action<Vector3, Vector3, Vector3> Strand = (pa, pb, normal) =>
        {
            Vector3 d = (pb - pa).normalized;
            Vector3 off = Vector3.Cross(normal, d).normalized * w;
            int i0 = v.Count;
            v.Add(pa + off); v.Add(pa - off); v.Add(pb + off); v.Add(pb - off);
            for (int q = 0; q < 4; q++) nrms.Add(normal);
            tri.AddRange(new[] { i0, i0 + 1, i0 + 2, i0 + 2, i0 + 1, i0 + 3, i0 + 2, i0 + 1, i0, i0 + 3, i0 + 1, i0 + 2 });
        };
        // roof
        for (int i = 0; i < NetCols; i++)
        {
            float a = i / (float)(NetCols - 1);
            for (int k = 0; k < along; k++) Strand(P(0, a, k / (float)along), P(0, a, (k + 1) / (float)along), Vector3.up);
        }
        for (int k = 1; k <= along; k++)
        {
            float t = k / (float)along;
            for (int i = 0; i < NetCols - 1; i++) Strand(P(0, i / (float)(NetCols - 1), t), P(0, (i + 1) / (float)(NetCols - 1), t), Vector3.up);
        }
        // sides
        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 nrm = new Vector3(s, 0f, 0f);
            for (int j = 0; j < NetRows; j++)
            {
                float a = j / (float)(NetRows - 1);
                for (int k = 0; k < along; k++) Strand(P(s, a, k / (float)along), P(s, a, (k + 1) / (float)along), nrm);
            }
            for (int k = 1; k <= along; k++)
            {
                float t = k / (float)along;
                for (int j = 0; j < NetRows - 1; j++) Strand(P(s, j / (float)(NetRows - 1), t), P(s, (j + 1) / (float)(NetRows - 1), t), nrm);
            }
        }
        Mesh m = new Mesh();
        m.name = "NetShell";
        m.SetVertices(v);
        m.SetNormals(nrms);   // set by hand: the strands are two-sided, so worked-out normals cancel to zero (NaN -> white glare)
        m.SetTriangles(tri, 0);
        m.RecalculateBounds();

        Transform old = goalRoot.Find("NetShell");
        GameObject go = old != null ? old.gameObject : new GameObject("NetShell");
        if (old == null)
        {
            go.transform.SetParent(goalRoot, false);
            go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            Transform backNet = goalRoot.Find("Net");
            Renderer nr = backNet != null ? backNet.GetComponent<Renderer>() : null;
            mr.sharedMaterial = nr != null && nr.sharedMaterial != null ? nr.sharedMaterial : GetMat(color);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        go.GetComponent<MeshFilter>().sharedMesh = m;
    }

    // After a goal the ball can never end up outside the net: the net soaks up its speed and keeps it
    // within the posts, under the crossbar and in front of the back net.
    void KeepBallInNet()
    {
        if (!ballScored) return;   // only once the goal has been given (a near miss is never pulled in)
        Vector3 p = rb.position;
        bool inGoal = p.z > GoalZ + 0.05f && Mathf.Abs(p.x) < GoalHalfWidth + 0.3f && p.y < GoalHeight + 0.3f;
        if (!inGoal) return;
        float r = BallDiameter * 0.5f;
        Vector3 v = rb.linearVelocity;
        v *= 0.92f;                                                     // the net soaks up the speed
        Vector3 q = p;
        float maxZ = NetBackZ + 0.25f;
        if (q.z > maxZ) { q.z = maxZ; if (v.z > 0f) v.z = -v.z * 0.1f; }
        float maxX = GoalHalfWidth - r;
        if (Mathf.Abs(q.x) > maxX) { q.x = Mathf.Sign(q.x) * maxX; v.x = -v.x * 0.1f; }
        float maxY = GoalHeight - r;
        if (q.y > maxY) { q.y = maxY; if (v.y > 0f) v.y = 0f; }
        if (q != p) rb.position = q;
        rb.linearVelocity = v;
    }

    void MakeNetWall(string name, Vector3 pos, Vector3 size, PhysicsMaterial mat, Transform parent)
    {
        GameObject g = new GameObject(name);
        g.transform.SetParent(parent, false);
        g.transform.position = pos;
        BoxCollider bc = g.AddComponent<BoxCollider>();
        bc.size = size;
        bc.sharedMaterial = mat;
    }

    void BuildBall()
    {
        Transform existingBall = FindRoot("Ball");
        if (existingBall != null)
        {
            ball = existingBall;
            rb = ball.GetComponent<Rigidbody>();
            BallHitReporter rep = ball.GetComponent<BallHitReporter>();
            if (rep == null) rep = ball.gameObject.AddComponent<BallHitReporter>();
            rep.OnHit = OnBallHit;
            return;
        }

        GameObject g = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        g.name = "Ball";
        g.transform.localScale = Vector3.one * BallDiameter;
        Paint(g, Color.white);
        ball = g.transform;

        PhysicsMaterial ballMat = new PhysicsMaterial("Ball");
        ballMat.bounciness = 0.6f;
        ballMat.dynamicFriction = 0.5f;
        ballMat.staticFriction = 0.5f;
        g.GetComponent<Collider>().sharedMaterial = Persist(ballMat);

        rb = g.AddComponent<Rigidbody>();
        rb.mass = 0.43f;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.4f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        BallHitReporter reporter = g.AddComponent<BallHitReporter>();
        reporter.OnHit = OnBallHit;

        // Optional: if you put a prefab called "SoccerBall" in Assets/Resources, it is used as the ball's look.
        GameObject prefab = Resources.Load<GameObject>("SoccerBall");
        if (prefab != null)
        {
            g.transform.position = Vector3.zero;
            GameObject look = Instantiate(prefab, g.transform);
            look.transform.localPosition = Vector3.zero;
            look.transform.localRotation = Quaternion.identity;
            foreach (Collider col in look.GetComponentsInChildren<Collider>()) Kill(col);
            foreach (Rigidbody body in look.GetComponentsInChildren<Rigidbody>()) Kill(body);

            Renderer[] rs = look.GetComponentsInChildren<Renderer>();
            if (rs.Length > 0)
            {
                Bounds b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (size > 0.0001f)
                {
                    look.transform.localScale *= BallDiameter / size;
                    Bounds nb = rs[0].bounds;
                    for (int i = 1; i < rs.Length; i++) nb.Encapsulate(rs[i].bounds);
                    look.transform.position += g.transform.position - nb.center;
                }
                g.GetComponent<MeshRenderer>().enabled = false;
            }
            else
            {
                Kill(look);
            }
        }
        g.transform.position = new Vector3(0f, BallDiameter * 0.5f, 0f);
    }

    // ==================================================================
    // UI
    // ==================================================================
    void BuildUI()
    {
        Font builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Font bodyF = bodyFont != null ? bodyFont : builtin;
        Font boldF = boldFont != null ? boldFont : builtin;
        Font titleF = titleFont != null ? titleFont : boldF;
        font = boldF;

        Transform existingUI = FindRoot("UI");
        if (existingUI != null)
        {
            scoreText = existingUI.Find("Score").GetComponent<Text>();
            messageText = existingUI.Find("Message").GetComponent<Text>();
            hintText = existingUI.Find("Hint").GetComponent<Text>();
            Transform bar = existingUI.Find("PowerBar");
            powerFillImage = bar.Find("Fill").GetComponent<Image>();
            powerFill = powerFillImage.rectTransform;
            reticle = existingUI.Find("Reticle").GetComponent<Image>();
            reticle.sprite = MakeReticleSprite();   // always the current look, even in an older built scene
            reticle.rectTransform.sizeDelta = new Vector2(56f, 56f);
            hud = existingUI.GetComponent<Hud>();
            return;
        }

        GameObject ui = new GameObject("UI");
        Canvas canvas = ui.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = ui.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        Transform root = ui.transform;

        // dark TV-style panel behind the score
        GameObject panel = new GameObject("ScorePanel");
        panel.transform.SetParent(root, false);
        Image panelImg = panel.AddComponent<Image>();
        panelImg.color = new Color(0.03f, 0.05f, 0.1f, 0.8f);
        panelImg.raycastTarget = false;
        if (Hud.PanelSprite != null) { panelImg.sprite = Hud.PanelSprite; panelImg.type = Image.Type.Sliced; }
        RectTransform prt = panelImg.rectTransform;
        prt.anchorMin = prt.anchorMax = new Vector2(0f, 1f);
        prt.pivot = new Vector2(0f, 1f);
        prt.anchoredPosition = new Vector2(30f, -24f);
        prt.sizeDelta = new Vector2(600f, 124f);
        GameObject accent = new GameObject("ScoreAccent");
        accent.transform.SetParent(panel.transform, false);
        Image accentImg = accent.AddComponent<Image>();
        accentImg.color = new Color(1f, 0.8f, 0.15f);
        accentImg.raycastTarget = false;
        RectTransform art = accentImg.rectTransform;
        art.anchorMin = new Vector2(0f, 0f);
        art.anchorMax = new Vector2(0f, 1f);
        art.pivot = new Vector2(0f, 0.5f);
        art.anchoredPosition = Vector2.zero;
        art.sizeDelta = new Vector2(8f, 0f);

        scoreText = MakeText("Score", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(54f, -34f), 32, TextAnchor.UpperLeft);
        scoreText.gameObject.SetActive(false);   // the shot circles on the scoreboard replace this text
        messageText = MakeText("Message", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -110f), 96, TextAnchor.UpperCenter);
        hintText = MakeText("Hint", root, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 200f), 28, TextAnchor.LowerCenter);
        hintText.color = new Color(0.85f, 0.92f, 1f);
        hintText.font = bodyF;
        messageText.font = titleF;

        // power bar
        GameObject bg = new GameObject("PowerBar");
        bg.transform.SetParent(root, false);
        Image bgImage = bg.AddComponent<Image>();
        bgImage.color = new Color(0f, 0f, 0f, 0.65f);
        if (Hud.PanelSprite != null) { bgImage.sprite = Hud.PanelSprite; bgImage.type = Image.Type.Sliced; }
        RectTransform bgRt = bgImage.rectTransform;
        bgRt.anchorMin = bgRt.anchorMax = new Vector2(0.5f, 0f);
        bgRt.pivot = new Vector2(0.5f, 0f);
        bgRt.anchoredPosition = new Vector2(0f, 70f);
        bgRt.sizeDelta = new Vector2(720f, 36f);
        bg.SetActive(false);   // old flat power bar - replaced by the segmented PowerPanel

        powerFillImage = MakeBarPart("Fill", bgRt, 0f, 0f, new Color(1f, 0.8f, 0.2f));
        powerFill = powerFillImage.rectTransform;
        MakeBarPart("SweetZone", bgRt, SweetSpot - SweetWidth, SweetSpot + SweetWidth, new Color(0.2f, 1f, 0.4f, 0.45f));

        // reticle
        GameObject r = new GameObject("Reticle");
        r.transform.SetParent(root, false);
        reticle = r.AddComponent<Image>();
        reticle.sprite = MakeReticleSprite();
        reticle.rectTransform.sizeDelta = new Vector2(56f, 56f);
        reticle.color = new Color(1f, 1f, 1f, 0.8f);
        reticle.raycastTarget = false;

        hud = Hud.Build(root, bodyF, boldF, titleF, SweetSpot - SweetWidth, SweetSpot + SweetWidth);
    }

    Text MakeText(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, int size, TextAnchor align)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Text t = go.AddComponent<Text>();
        t.font = font;
        t.fontSize = size;
        t.alignment = align;
        t.color = Color.white;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1200f, 120f);
        Outline o = go.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.9f);
        o.effectDistance = new Vector2(3f, -3f);
        return t;
    }

    Image MakeBarPart(string name, RectTransform parent, float from, float to, Color color)
    {
        GameObject g = new GameObject(name);
        g.transform.SetParent(parent, false);
        Image img = g.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        RectTransform rt = img.rectTransform;
        rt.anchorMin = new Vector2(from, 0f);
        rt.anchorMax = new Vector2(to, 1f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return img;
    }

    Sprite MakeReticleSprite()
    {
        Texture2D tex = MakeReticleTexture();
        return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 64f);
    }

    // A thin, soft painted-on-the-goal target: a fine ring with a tiny centre dot, no crosshair lines.
    public static Texture2D MakeReticleTexture()
    {
        int n = 128;
        Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float c = (n - 1) * 0.5f;
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c)) / c;
                float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.055f);
                float dot = Mathf.Clamp01(1f - d / 0.07f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Max(ring, dot)));
            }
        }
        tex.Apply();
        return tex;
    }

    void UpdatePowerBar()
    {
        powerFill.anchorMax = new Vector2(Mathf.Clamp01(power), 1f);
        bool inZone = Mathf.Abs(power - SweetSpot) <= SweetWidth;
        Color heat = Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(1f, 0.25f, 0.15f), Mathf.Clamp01(power) * Mathf.Clamp01(power));
        powerFillImage.color = inZone ? new Color(0.3f, 1f, 0.45f) : heat;
    }
}
