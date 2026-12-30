using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

// One full-screen menu page (main menu, player select, settings, pause, win / lose). Items slide in one after another,
// buttons are Image + Text objects that PenaltyGame clicks through Hud.Poll (mouse only, no EventSystem needed).
[System.Serializable]
public class MenuScreen
{
    public GameObject root;
    public RectTransform[] items;
    public CanvasGroup[] groups;
    public Vector2[] home;
    public RectTransform[] buttons;
    public Image[] images;
    public Color[] colors;
    public Text[] labels;
    [System.NonSerialized] public float[] hover;
    [System.NonSerialized] public float[] punch;
    [System.NonSerialized] public float clock;
}

// Everything on screen apart from the basic message text: shootout scoreboard, power + curve meter, animated reticle,
// result flash, cinematic bars, title card and all the menu screens.
// Built once as real objects under "UI" (PenaltyGame.BuildUI), animated here.
public class Hud : MonoBehaviour
{
    public static Sprite CircleSprite;   // set by the editor tool
    public static Sprite PanelSprite;
    public static Sprite TrophySprite;
    public static Sprite LogoSprite;     // TopBins logo
    public static Sprite ButtonSprite;   // Kenney button (falls back to the plain panel)
    public const string Tagline = "ONE SHOT. ONE GOAL. ALL THE GLORY!!!";

    public const int ScreenMain = 0, ScreenSetup = 1, ScreenSettings = 2, ScreenPause = 3, ScreenEnd = 4, ScreenControls = 5, ScreenPlayers = 6, ScreenTrophy = 7, ScreenStats = 8, ScreenLocker = 9, ScreenCareer = 10, ScreenModes = 11, ScreenAchievements = 12, ScreenGuide = 13;
    const int MaxPips = 10;
    const int SegCount = 30;
    const float CurveCentre = 610f, CurveHalf = 220f, CurveY = -52f;

    // ---- saved in the scene ----
    public GameObject[] playHud;               // hidden while a menu screen is showing
    public Image[] pips0, pips1;               // shot tracker rows: you, computer
    public Image[] turnBars;
    public Text[] scoreTexts, nameTexts;
    public Image flash;
    public RectTransform barTop, barBottom;
    public Text titleMain, titleSub;
    public Image reticle;
    public Text hint;

    public CanvasGroup powerGroup;
    public Image[] segs;
    public Image sweetBar, curveMarker;
    public Text perfectText, powerPct, powerLabel, curveLabel;
    public Image powerBadge;
    public float sweetFrom, sweetTo;

    public MenuScreen[] screens;
    public Image[] cardRings;
    public Text[] cardTags, nameLabels;
    public Text[] bindTexts;          // controls screen: [action * 2 + slot]
    public Text pauseScore, setupSummary;
    public Text endTitle, endScore, endSub;
    public Text[] endNames, endScores;
    public Image[] endPips0, endPips1;
    public Image endDim;
    public RectTransform[] confetti;
    public GameObject replayBadge;
    public Text caption;
    public CanvasGroup captionGroup;
    public RectTransform trophyImg, trophyGlow;
    public Text trophySub;
    public RectTransform logo, logoShine;
    public Text tagline;
    public RectTransform taglineFrame;
    public RectTransform logoRoot;
    public Text dailyText;
    public Text[] statNames, statValues;
    public Text[] lockerNames, lockerStatus;
    public Text bonusText;
    public Text powerShotText, nervesText;
    public Text endExtra;
    public Image trophyImage;
    public Text careerClub, careerInfo, careerNext, careerOffer;
    public Text[] achNames, achDescs;
    public Image[] achCards;
    public Text achCount;
    public RectTransform achToast, keeperCard;
    public Text achToastText, keeperNick, keeperStyle, keeperTip;
    public Image keeperCardAccent;
    public Text runUpText;
    [System.NonSerialized] public string runUpLabel = "";
    public Text perfText;
    public Text guideTitle, guideBody;
    public Text[] careerLadder;
    public Image[] careerLadderBars;
    public Text trophyTitle;
    public Image[] confettiImg;

    // ---- driven by PenaltyGame every frame ----
    [System.NonSerialized] public bool charging, cinematic, showPower;
    [System.NonSerialized] public float power01, curve01;
    [System.NonSerialized] public float lastClick01;
    [System.NonSerialized] public bool replay, powerShot;
    [System.NonSerialized] public float pressure01;
    [System.NonSerialized] public bool touchMode, touchShooting, touchPower, hintsOn = true;

    // phone controls, gamepad cursor, "rotate your phone" and the tutorial card (built with the rest of the HUD)
    public RectTransform[] touchButtons;     // 0 curve left, 1 curve right, 2 power, 3 pause
    public Image[] touchImages;
    public RectTransform padCursor;
    public GameObject rotateHint;
    public CanvasGroup tutorialGroup;
    public Text tutorialTag, tutorialBody;
    float tutorialTarget;
    int[] statTargets;
    float captionClock = 99f;

    int current = -1;
    float titleClock = 99f;
    float flashAlpha;
    Color flashColor = Color.white;
    float barHeight;
    float[,] pipPop;
    int[] counts = new int[2];
    int turnRow, pipOffset;
    bool wasPerfect;
    float perfectPop = 99f;
    string[] fieldText = { "", "" };
    int fieldFocus = -1;
    bool confettiOn;
    Vector2[] confVel;
    float[] confSpin;

    void Awake()
    {
        pipPop = new float[2, MaxPips];
        for (int r = 0; r < 2; r++) for (int i = 0; i < MaxPips; i++) pipPop[r, i] = 99f;
    }

    static float EaseOutQuad(float t) { return 1f - (1f - t) * (1f - t); }

    // ==================================================================
    // API for PenaltyGame
    // ==================================================================
    public void SetNames(string you, string cpu, Color youColor, Color cpuColor)
    {
        if (nameTexts == null || nameTexts.Length < 2) return;
        nameTexts[0].text = you; nameTexts[0].color = youColor;
        nameTexts[1].text = cpu; nameTexts[1].color = cpuColor;
    }

    public void SetShots(List<int> r0, List<int> r1, int perSide, int s0, int s1, bool humanTurn)
    {
        if (pips0 == null || pips1 == null) return;
        FillPips(new[] { pips0, pips1 }, r0, r1, perSide, true);
        turnRow = humanTurn ? 0 : 1;
        if (scoreTexts != null && scoreTexts.Length == 2)
        {
            scoreTexts[0].text = s0.ToString();
            scoreTexts[1].text = s1.ToString();
        }
    }

    void FillPips(Image[][] pr, List<int> r0, List<int> r1, int perSide, bool animate)
    {
        List<int>[] rows = { r0, r1 };
        int count = Mathf.Max(perSide, Mathf.Max(r0.Count, r1.Count));
        int offset = Mathf.Max(0, count - MaxPips);
        if (animate) pipOffset = offset;
        for (int k = 0; k < 2; k++)
        {
            for (int i = 0; i < MaxPips; i++)
            {
                int idx = offset + i;
                Image pip = pr[k][i];
                bool visible = idx < count;
                pip.gameObject.SetActive(visible);
                if (!visible) continue;
                if (idx < rows[k].Count)
                {
                    pip.color = rows[k][idx] == 1 ? GoodColor : BadColor;
                    pip.rectTransform.localScale = Vector3.one * (ColorBlind && rows[k][idx] != 1 ? 0.65f : 1f);   // misses also smaller
                    if (animate && idx == rows[k].Count - 1 && rows[k].Count > counts[k]) pipPop[k, i] = 0f;
                }
                else
                {
                    pip.color = new Color(1f, 1f, 1f, 0.18f);
                    pip.rectTransform.localScale = Vector3.one;
                }
            }
            if (animate) counts[k] = rows[k].Count;
        }
    }

    public void Flash(Color c, float strength)
    {
        flashColor = c;
        flashAlpha = strength;
    }

    public void PlayTitle(string main, string sub)
    {
        if (titleMain == null) return;
        titleMain.text = main;
        if (titleSub != null) titleSub.text = sub;
        titleMain.gameObject.SetActive(true);
        if (titleSub != null) titleSub.gameObject.SetActive(true);
        titleClock = 0f;
    }

    public void SetPlayVisible(bool visible)
    {
        if (playHud == null) return;
        foreach (GameObject g in playHud) if (g != null) g.SetActive(visible);
    }

    // ---- menu screens ----
    public int Current { get { return current; } }
    public bool HasScreen(int id) { return screens != null && id >= 0 && id < screens.Length && screens[id] != null && screens[id].root != null; }

    public void ShowScreen(int id)
    {
        current = id;
        if (screens == null) return;
        for (int i = 0; i < screens.Length; i++)
        {
            MenuScreen s = screens[i];
            if (s == null || s.root == null) continue;
            s.root.SetActive(i == id);
            if (i == id)
            {
                s.clock = 0f;
                s.hover = new float[s.buttons.Length];
                s.punch = new float[s.buttons.Length];
                PlayEntrance(s, id);
            }
        }
        if (id != ScreenEnd && id != ScreenTrophy) SetConfetti(false);
        if (id < 0) return;
        if (id == ScreenPlayers) fieldFocus = -1;
    }

    // items slide and fade in one after another (DOTween, unscaled so it also works while paused)
    void PlayEntrance(MenuScreen s, int id)
    {
        float delay = id == ScreenMain ? 0.7f : 0.03f;   // the main menu waits for the logo to land
        for (int i = 0; i < s.items.Length; i++)
        {
            RectTransform rt = s.items[i];
            if (rt == null) continue;
            rt.DOKill();
            rt.anchoredPosition = s.home[i] + new Vector2(i % 2 == 0 ? -140f : 140f, -20f);
            rt.DOAnchorPos(s.home[i], 0.5f).SetEase(Ease.OutBack).SetDelay(delay + i * 0.045f).SetUpdate(true);
            if (s.groups[i] != null)
            {
                s.groups[i].DOKill();
                s.groups[i].alpha = 0f;
                s.groups[i].DOFade(1f, 0.35f).SetDelay(delay + i * 0.045f).SetUpdate(true);
            }
        }
        if (id == ScreenMain && logoRoot != null)
        {
            logoRoot.DOKill();
            logoRoot.localScale = Vector3.zero;
            logoRoot.localRotation = Quaternion.Euler(0f, 0f, -14f);
            logoRoot.DOScale(1f, 1.1f).SetEase(Ease.OutElastic, 1.1f, 0.45f).SetUpdate(true);
            logoRoot.DOLocalRotate(Vector3.zero, 0.8f).SetEase(Ease.OutBack).SetUpdate(true);
        }
        if (id == ScreenStats && statValues != null && statTargets != null)
        {
            for (int i = 0; i < statValues.Length && i < statTargets.Length; i++)
            {
                Text t = statValues[i];
                int target = statTargets[i];
                float v = 0f;
                DOTween.To(() => v, x => { v = x; t.text = Mathf.RoundToInt(v).ToString(); }, target, 1.2f)
                       .SetDelay(0.3f + i * 0.04f).SetEase(Ease.OutCubic).SetUpdate(true);
            }
        }
        if (id == ScreenEnd && endTitle != null)
        {
            endTitle.rectTransform.DOKill();
            endTitle.rectTransform.localScale = Vector3.one * 2.6f;
            endTitle.rectTransform.DOScale(1f, 0.6f).SetEase(Ease.OutBack).SetUpdate(true);
        }
        if (id == ScreenTrophy && trophyImg != null)
        {
            trophyImg.DOKill();
            trophyImg.anchoredPosition = new Vector2(0f, 700f);
            trophyImg.DOAnchorPos(new Vector2(0f, 60f), 1f).SetEase(Ease.OutBounce).SetUpdate(true);
        }
    }

    // ---- extra screens ----
    public void SetDaily(string text) { if (dailyText != null) dailyText.text = text; }

    public void SetStats(string[] names, int[] values)
    {
        statTargets = values;
        if (statNames == null) return;
        for (int i = 0; i < statNames.Length; i++)
        {
            bool on = i < names.Length;
            statNames[i].gameObject.SetActive(on);
            statValues[i].gameObject.SetActive(on);
            if (!on) continue;
            statNames[i].text = names[i];
            statValues[i].text = "0";
        }
    }

    public void SetLockerCard(int i, string name, string status, bool unlocked, bool equipped)
    {
        if (lockerNames == null || i >= lockerNames.Length) return;
        lockerNames[i].text = name;
        lockerStatus[i].text = status;
        lockerStatus[i].color = equipped ? new Color(0.45f, 1f, 0.55f) : (unlocked ? new Color(1f, 1f, 1f, 0.75f) : new Color(1f, 0.55f, 0.45f));
        lockerNames[i].color = unlocked ? Color.white : new Color(1f, 1f, 1f, 0.45f);
        MenuScreen s = screens[ScreenLocker];
        if (i < s.colors.Length)
            s.colors[i] = equipped ? new Color(0.12f, 0.45f, 0.28f, 0.96f) : (unlocked ? NavyBtn : new Color(0.12f, 0.1f, 0.18f, 0.9f));
    }

    public void SetCareer(string club, Color clubColor, string info, string next, string offer, string[] ladder, int current)
    {
        if (careerClub != null) { careerClub.text = club; careerClub.color = clubColor; }
        if (careerInfo != null) careerInfo.text = info;
        if (careerNext != null) careerNext.text = next;
        if (careerOffer != null) careerOffer.text = offer;
        if (careerLadder == null) return;
        for (int i = 0; i < careerLadder.Length; i++)
        {
            bool here = i == current;
            careerLadder[i].text = (i < ladder.Length ? ladder[i] : "") + (here ? "      <  YOU ARE HERE" : "");
            careerLadder[i].color = here ? Gold : (i < current ? new Color(1f, 1f, 1f, 0.55f) : new Color(0.6f, 1f, 0.7f, 0.85f));
            if (careerLadderBars != null && i < careerLadderBars.Length && careerLadderBars[i] != null)
                careerLadderBars[i].color = here ? new Color(0.24f, 0.13f, 0.5f, 0.95f) : new Color(0.05f, 0.03f, 0.14f, 0.7f);
        }
    }

    public void SetAchievement(int i, string name, string desc, bool unlocked)
    {
        if (achNames == null || i >= achNames.Length) return;
        achNames[i].text = (unlocked ? "" : "LOCKED:  ") + name;
        achNames[i].color = unlocked ? Gold : new Color(1f, 1f, 1f, 0.45f);
        achDescs[i].text = desc;
        achDescs[i].color = unlocked ? Color.white : new Color(1f, 1f, 1f, 0.4f);
        achCards[i].color = unlocked ? new Color(0.24f, 0.13f, 0.5f, 0.95f) : new Color(0.05f, 0.03f, 0.14f, 0.85f);
    }

    public void SetAchievementCount(int have, int total)
    {
        if (achCount != null) achCount.text = have + " / " + total + " UNLOCKED";
    }

    // slides down from the top for a few seconds
    public void ShowAchievement(string name)
    {
        if (achToast == null) return;
        if (achToastText != null) achToastText.text = name;
        achToast.gameObject.SetActive(true);
        achToast.DOKill();
        achToast.anchoredPosition = new Vector2(0f, 140f);
        Sequence q = DOTween.Sequence().SetUpdate(true);
        q.Append(achToast.DOAnchorPos(new Vector2(0f, -20f), 0.45f).SetEase(Ease.OutBack));
        q.AppendInterval(3f);
        q.Append(achToast.DOAnchorPos(new Vector2(0f, 140f), 0.35f).SetEase(Ease.InBack));
        q.OnComplete(() => achToast.gameObject.SetActive(false));
    }

    // the CPU keeper's card slides in from the right before the shootout
    public void ShowKeeperCard(string nick, string style, string tip, Color accent)
    {
        if (keeperCard == null) return;
        if (keeperNick != null) { keeperNick.text = nick; keeperNick.color = accent; }
        if (keeperStyle != null) keeperStyle.text = style;
        if (keeperTip != null) keeperTip.text = tip;
        if (keeperCardAccent != null) keeperCardAccent.color = accent;
        keeperCard.gameObject.SetActive(true);
        keeperCard.DOKill();
        keeperCard.anchoredPosition = new Vector2(620f, 60f);
        Sequence q = DOTween.Sequence().SetUpdate(true);
        q.AppendInterval(0.6f);
        q.Append(keeperCard.DOAnchorPos(new Vector2(-30f, 60f), 0.5f).SetEase(Ease.OutCubic));
        q.AppendInterval(5f);
        q.Append(keeperCard.DOAnchorPos(new Vector2(620f, 60f), 0.4f).SetEase(Ease.InCubic));
        q.OnComplete(() => keeperCard.gameObject.SetActive(false));
    }

    // how-to-play guide: shows one page and lights up its tab
    public void SetGuidePage(int page, string title, string body)
    {
        if (guideTitle != null) guideTitle.text = title;
        if (guideBody != null) guideBody.text = body;
        if (screens == null || ScreenGuide >= screens.Length || screens[ScreenGuide] == null) return;
        MenuScreen g = screens[ScreenGuide];
        for (int i = 0; i < 7 && i < g.colors.Length; i++)
            g.colors[i] = i == page ? GreenBtn : NavyBtn;
    }

    public void SetPerf(string text)
    {
        if (perfText == null) return;
        bool on = !string.IsNullOrEmpty(text);
        if (perfText.gameObject.activeSelf != on) perfText.gameObject.SetActive(on);
        perfText.text = text;
    }

    public void SetEndExtra(string text) { if (endExtra != null) endExtra.text = text; }

    // big stamped bonus text: TOP BINS!, PANENKA!, POWER SHOT!
    public void ShowBonus(string text, Color c)
    {
        if (bonusText == null) return;
        RectTransform rt = bonusText.rectTransform;
        rt.DOKill();
        bonusText.DOKill();
        bonusText.text = text;
        bonusText.color = new Color(c.r, c.g, c.b, 0f);
        bonusText.gameObject.SetActive(true);
        rt.localScale = Vector3.one * 3f;
        rt.localRotation = Quaternion.Euler(0f, 0f, -8f);
        Sequence q = DOTween.Sequence();
        q.Append(rt.DOScale(1f, 0.35f).SetEase(Ease.OutBack));
        q.Join(bonusText.DOFade(1f, 0.2f));
        q.Append(rt.DOPunchRotation(new Vector3(0f, 0f, 6f), 0.4f, 8, 0.6f));
        q.AppendInterval(1.0f);
        q.Append(bonusText.DOFade(0f, 0.4f));
        q.Join(rt.DOScale(1.3f, 0.4f));
        q.OnComplete(() => bonusText.gameObject.SetActive(false));
    }

    public void HideButton(int screen, int index)
    {
        if (screens == null || screen >= screens.Length) return;
        MenuScreen s = screens[screen];
        if (index < s.buttons.Length) s.buttons[index].gameObject.SetActive(false);
    }

    public void SetLabel(int screen, int index, string text)
    {
        if (screens == null || screen >= screens.Length) return;
        MenuScreen s = screens[screen];
        if (index < s.labels.Length && s.labels[index] != null) s.labels[index].text = text;
    }

    public void SetCards(int humanNumber, int mode)
    {
        bool twoPlayer = mode == 1;
        if (cardRings == null || cardTags == null) return;
        bool sevenIsYou = humanNumber == 7;
        string me = twoPlayer ? "PLAYER 1" : "YOU";
        string other = twoPlayer ? "PLAYER 2" : "COMPUTER";
        cardRings[0].gameObject.SetActive(sevenIsYou);
        cardRings[1].gameObject.SetActive(!sevenIsYou);
        cardTags[0].text = sevenIsYou ? me : other;
        cardTags[1].text = sevenIsYou ? other : me;
        cardTags[0].color = sevenIsYou ? Gold : new Color(1f, 1f, 1f, 0.55f);
        cardTags[1].color = sevenIsYou ? new Color(1f, 1f, 1f, 0.55f) : Gold;
        if (nameLabels != null && nameLabels.Length == 2)
        {
            nameLabels[0].text = twoPlayer ? "PLAYER 1 NAME" : "YOUR NAME";
            nameLabels[1].text = mode == 1 ? "PLAYER 2 NAME" : (mode == 2 ? "FIRST OPPONENT (FIXED)" : mode == 3 ? "OPPONENT (SET BY THE LEAGUE)" : "OPPONENT NAME");
        }
    }

    public void SetButtonVisible(int screen, int index, bool visible)
    {
        if (screens == null || screen >= screens.Length) return;
        MenuScreen s = screens[screen];
        if (index < s.buttons.Length) s.buttons[index].gameObject.SetActive(visible);
    }

    // TV-style commentary line in the top right corner
    public void ShowCaption(string text)
    {
        if (caption == null) return;
        caption.text = text;
        captionClock = 0f;
    }

    public void SetTrophy(string cupName, string sub, Color tint)
    {
        if (trophySub != null) trophySub.text = sub;
        if (trophyTitle != null) trophyTitle.text = cupName + " CHAMPIONS!";
        if (trophyImage != null) trophyImage.color = tint;
        SetConfetti(true);
    }

    public void SetConfetti(bool on)
    {
        confettiOn = on;
        if (confetti == null) return;
        if (confVel == null || confVel.Length != confetti.Length)
        {
            confVel = new Vector2[confetti.Length];
            confSpin = new float[confetti.Length];
        }
        for (int i = 0; i < confetti.Length; i++)
        {
            if (on) ResetConfetti(i, true);
            confetti[i].gameObject.SetActive(on);
        }
    }

    public void SetBinding(int action, int slot, string text, bool waiting)
    {
        int i = action * 2 + slot;
        if (bindTexts == null || i >= bindTexts.Length || bindTexts[i] == null) return;
        bindTexts[i].text = waiting ? "PRESS A KEY" : text;
        bindTexts[i].color = waiting ? Gold : (slot == 0 ? Color.white : new Color(1f, 1f, 1f, 0.7f));
    }

    public void SetFields(string you, string cpu, int focus)
    {
        fieldText[0] = you;
        fieldText[1] = cpu;
        fieldFocus = focus;
    }

    public void SetSummary(string text)
    {
        if (setupSummary != null) setupSummary.text = text;
    }

    public void SetPauseScore(string text)
    {
        if (pauseScore != null) pauseScore.text = text;
    }

    public void SetEnd(bool won, string title, string sub, string you, string cpu, int s0, int s1, List<int> r0, List<int> r1, int perSide)
    {
        if (endTitle != null)
        {
            endTitle.text = title;
            endTitle.color = won ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.4f, 0.38f);
        }
        if (endScore != null) endScore.text = s0 + "  -  " + s1;
        if (endSub != null) endSub.text = sub;
        if (endNames != null && endNames.Length == 2) { endNames[0].text = you; endNames[1].text = cpu; }
        if (endScores != null && endScores.Length == 2) { endScores[0].text = s0.ToString(); endScores[1].text = s1.ToString(); }
        if (endPips0 != null && endPips1 != null) FillPips(new[] { endPips0, endPips1 }, r0, r1, perSide, false);
        if (endDim != null) endDim.color = won ? new Color(0.02f, 0.07f, 0.12f, 0.72f) : new Color(0.14f, 0.02f, 0.03f, 0.78f);
        SetConfetti(won);
    }

    void ResetConfetti(int i, bool anywhere)
    {
        float x = Random.Range(-980f, 980f);
        float y = anywhere ? Random.Range(-560f, 620f) : 600f + Random.Range(0f, 120f);
        confetti[i].anchoredPosition = new Vector2(x, y);
        confVel[i] = new Vector2(Random.Range(-40f, 40f), -Random.Range(120f, 330f));
        confSpin[i] = Random.Range(-240f, 240f);
        float s = Random.Range(0.6f, 1.4f);
        confetti[i].localScale = new Vector3(s, s, 1f);
        Color[] palette =
        {
            new Color(1f, 0.85f, 0.1f), new Color(0.95f, 0.25f, 0.25f), new Color(0.3f, 0.7f, 1f),
            new Color(0.35f, 0.95f, 0.5f), Color.white, new Color(1f, 0.5f, 0.85f)
        };
        confettiImg[i].color = palette[Random.Range(0, palette.Length)];
    }

    // returns the index of the button that was clicked this frame (or -1)
    public int hoverIndex = -1;   // the button under the pointer (for the hover tick)

    public int Poll(Vector2 mouse, bool pressed)
    {
        hoverIndex = -1;
        if (screens == null || current < 0 || current >= screens.Length) return -1;
        MenuScreen s = screens[current];
        if (s.buttons == null || s.hover == null) return -1;
        int hit = -1;
        for (int i = 0; i < s.buttons.Length; i++)
            if (s.buttons[i] != null && s.buttons[i].gameObject.activeInHierarchy &&
                RectTransformUtility.RectangleContainsScreenPoint(s.buttons[i], mouse, null)) hit = i;
        hoverIndex = hit;
        for (int i = 0; i < s.buttons.Length; i++)
            s.hover[i] = Mathf.MoveTowards(s.hover[i], i == hit ? 1f : 0f, Time.unscaledDeltaTime * 9f);
        if (hit >= 0 && pressed && s.clock > 0.25f)
        {
            s.punch[hit] = 0.15f;
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(s.buttons[hit], mouse, null, out local);
            Rect r = s.buttons[hit].rect;
            lastClick01 = Mathf.Clamp01((local.x - r.xMin) / Mathf.Max(1f, r.width));
            return hit;
        }
        return -1;
    }

    // ==================================================================
    // ANIMATION
    // ==================================================================
    void Update()
    {
        float dt = Time.deltaTime;
        float time = Time.time;

        UpdateScreen();
        UpdateScoreboard(dt, time);

        if (replayBadge != null)
        {
            if (replayBadge.activeSelf != replay) replayBadge.SetActive(replay);
            Transform dot = replayBadge.transform.Find("Dot");
            if (dot != null) dot.gameObject.SetActive(Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f);
        }
        if (captionGroup != null)
        {
            captionClock += dt;
            float a = Mathf.Clamp01(captionClock / 0.25f) * Mathf.Clamp01((3.2f - captionClock) / 0.5f);
            captionGroup.alpha = a;
            captionGroup.transform.localScale = new Vector3(1f, Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(captionClock / 0.2f)), 1f);
        }

        if (flash != null)
        {
            flashAlpha = Mathf.MoveTowards(flashAlpha, 0f, dt * 1.6f);
            flash.color = new Color(flashColor.r, flashColor.g, flashColor.b, flashAlpha);
        }

        // cinematic bars slide in during the reaction shots
        float target = cinematic ? 84f : 0f;
        barHeight = Mathf.MoveTowards(barHeight, target, dt * 260f);
        if (barTop != null) barTop.sizeDelta = new Vector2(0f, barHeight);
        if (barBottom != null) barBottom.sizeDelta = new Vector2(0f, barHeight);

        // title card: fade in, hold, fade out
        if (titleMain != null && titleClock < 4f)
        {
            titleClock += dt;
            float a = Mathf.Clamp01(titleClock / 0.4f) * Mathf.Clamp01((2.6f - titleClock) / 0.7f);
            float sc = 1f + 0.12f * (1f - EaseOutQuad(Mathf.Clamp01(titleClock / 1.0f)));
            Color c = titleMain.color; c.a = a; titleMain.color = c;
            titleMain.rectTransform.localScale = new Vector3(sc, sc, 1f);
            if (titleSub != null)
            {
                Color c2 = titleSub.color; c2.a = a * Mathf.Clamp01((titleClock - 0.3f) / 0.4f); titleSub.color = c2;
            }
            if (titleClock >= 2.6f)
            {
                titleMain.gameObject.SetActive(false);
                if (titleSub != null) titleSub.gameObject.SetActive(false);
                titleClock = 99f;
            }
        }

        UpdatePower(dt, time);

        // reticle: slow spin and pulse, tightens while charging
        if (reticle != null && reticle.enabled)
        {
            float tight = charging ? Mathf.Lerp(1f, 0.72f, power01) : 1f;
            float pulse = 1f + 0.03f * Mathf.Sin(time * 3f);
            reticle.rectTransform.localScale = Vector3.one * (tight * pulse);
            reticle.rectTransform.localRotation = Quaternion.identity;
            Color rc = Color.Lerp(new Color(1f, 1f, 1f), new Color(1f, 0.82f, 0.35f), charging ? power01 : 0f);
            rc.a = 0.78f;
            reticle.color = rc;
        }

        if (hint != null)
        {
            Color c = hint.color;
            float want = (counts[0] + counts[1]) == 0 ? 1f : 0.6f;
            if (!hintsOn) want = 0f;
            c.a = Mathf.MoveTowards(c.a, want, dt * (hintsOn ? 1f : 4f));
            hint.color = c;
        }

        if (runUpText != null)
        {
            bool on = !string.IsNullOrEmpty(runUpLabel) && current < 0;
            if (runUpText.gameObject.activeSelf != on) runUpText.gameObject.SetActive(on);
            if (on) runUpText.text = runUpLabel;
        }

        // phone buttons only show while playing on a touch screen
        if (touchButtons != null)
        {
            bool playing = current < 0;
            for (int i = 0; i < touchButtons.Length; i++)
            {
                if (touchButtons[i] == null) continue;
                bool on = touchMode && playing && (i == 3 || touchShooting) && (i != 4 || !string.IsNullOrEmpty(runUpLabel));
                if (touchButtons[i].gameObject.activeSelf != on) touchButtons[i].gameObject.SetActive(on);
            }
            if (touchImages != null && touchImages.Length > 2 && touchImages[2] != null)
                touchImages[2].color = touchPower ? GreenBtn : NavyBtn;
        }
        if (tutorialGroup != null)
        {
            tutorialGroup.alpha = Mathf.MoveTowards(tutorialGroup.alpha, tutorialTarget, Time.unscaledDeltaTime * 4f);
            if (tutorialGroup.alpha <= 0f && tutorialTarget <= 0f && tutorialGroup.gameObject.activeSelf) tutorialGroup.gameObject.SetActive(false);
        }
    }

    // which phone button (if any) is under this touch: 0 curve left, 1 curve right, 2 power, 3 pause
    public int TouchButtonAt(Vector2 screenPos)
    {
        if (touchButtons == null) return -1;
        for (int i = 0; i < touchButtons.Length; i++)
        {
            RectTransform b = touchButtons[i];
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            if (RectTransformUtility.RectangleContainsScreenPoint(b, screenPos, null))
            {
                b.DOKill(true);
                b.DOPunchScale(Vector3.one * 0.15f, 0.2f, 6, 0.5f).SetUpdate(true);
                return i;
            }
        }
        return -1;
    }

    public void SetPadCursor(Vector2 screenPos, bool visible)
    {
        if (padCursor == null) return;
        if (padCursor.gameObject.activeSelf != visible) padCursor.gameObject.SetActive(visible);
        if (visible)
        {
            padCursor.position = screenPos;
            padCursor.localRotation = Quaternion.Euler(0f, 0f, Time.unscaledTime * 90f);
        }
    }

    public void SetRotateHint(bool on)
    {
        if (rotateHint != null && rotateHint.activeSelf != on) rotateHint.SetActive(on);
    }

    // tutorial card at the top of the screen; null hides it
    public void SetTutorial(string tag, string body)
    {
        if (tutorialGroup == null) return;
        if (tag == null) { tutorialTarget = 0f; return; }
        tutorialGroup.gameObject.SetActive(true);
        tutorialTarget = 1f;
        if (tutorialTag != null) tutorialTag.text = tag;
        if (tutorialBody != null) tutorialBody.text = body;
        RectTransform rt = (RectTransform)tutorialGroup.transform;
        rt.DOKill(true);
        rt.DOPunchScale(Vector3.one * 0.06f, 0.35f, 5, 0.6f).SetUpdate(true);
    }

    void UpdateScreen()
    {
        if (screens == null || current < 0 || current >= screens.Length) return;
        MenuScreen s = screens[current];
        if (s == null || s.items == null || s.hover == null) return;
        float dt = Time.unscaledDeltaTime;
        s.clock += dt;

        for (int i = 0; i < s.buttons.Length; i++)
        {
            if (s.buttons[i] == null || !s.buttons[i].gameObject.activeInHierarchy) continue;
            s.punch[i] = Mathf.MoveTowards(s.punch[i], 0f, dt);
            float sc = 1f + 0.06f * s.hover[i] - s.punch[i] * 0.4f;
            s.buttons[i].localScale = new Vector3(sc, sc, 1f);
            Color b = s.colors[i];
            float k = 1f + 0.4f * s.hover[i];
            s.images[i].color = new Color(Mathf.Min(1f, b.r * k), Mathf.Min(1f, b.g * k), Mathf.Min(1f, b.b * k), b.a);
        }

        if (current == ScreenPlayers)
        {
            bool blink = Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f;
            for (int f = 0; f < 2; f++)
            {
                Text lbl = s.labels[2 + f];
                if (lbl == null) continue;
                string t = fieldText[f];
                if (fieldFocus == f) lbl.text = t + (blink ? "|" : " ");
                else lbl.text = t.Length == 0 ? "CLICK TO TYPE" : t;
                lbl.color = fieldFocus == f ? new Color(1f, 0.85f, 0.2f) : (t.Length == 0 ? new Color(1f, 1f, 1f, 0.4f) : Color.white);
            }
        }

        if (current == ScreenMain) AnimateLogo(s.clock);

        if (current == ScreenTrophy)
        {
            float tt = Time.unscaledTime;
            if (trophyImg != null)
            {
                float pop = EaseOutQuad(Mathf.Clamp01(s.clock / 0.8f));
                trophyImg.localScale = Vector3.one * (pop * (1f + 0.03f * Mathf.Sin(tt * 2.2f)));
                trophyImg.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(tt * 1.3f) * 3f);
            }
            if (trophyGlow != null)
            {
                trophyGlow.localRotation = Quaternion.Euler(0f, 0f, tt * 20f);
                trophyGlow.localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(tt * 3f));
            }
        }

        if ((current == ScreenEnd || current == ScreenTrophy) && confettiOn && confetti != null && confVel != null)
        {
            for (int i = 0; i < confetti.Length; i++)
            {
                confetti[i].anchoredPosition += confVel[i] * dt;
                confetti[i].localRotation = Quaternion.Euler(0f, 0f, Time.unscaledTime * confSpin[i]);
                if (confetti[i].anchoredPosition.y < -580f) ResetConfetti(i, false);
            }
        }
    }

    static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    // TopBins logo: drops in with a bounce, floats, a shine sweeps across it; the tagline types itself out
    void AnimateLogo(float clock)
    {
        float tt = Time.unscaledTime;
        if (logo != null)
        {
            float bob = 1f + 0.015f * Mathf.Sin(tt * 2f);
            logo.localScale = new Vector3(bob, bob, 1f);
            logo.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(tt * 1.1f) * 1.2f);
            logo.anchoredPosition = new Vector2(0f, Mathf.Sin(tt * 1.6f) * 7f);
        }
        if (logoShine != null)
        {
            float cycle = Mathf.Repeat(clock - 0.6f, 3.5f);   // a shine every 3.5 s
            logoShine.anchoredPosition = new Vector2(Mathf.Lerp(-1100f, 1100f, Mathf.Clamp01(cycle / 0.9f)), 0f);
        }
        if (taglineFrame != null)
        {
            // the banner unrolls sideways, then breathes gently
            float k = Mathf.Clamp01((clock - 0.75f) / 0.35f);
            float sx = k <= 0f ? 0f : EaseOutBack(k);
            float pulse = 1f + 0.02f * Mathf.Sin(tt * 2.4f);
            taglineFrame.localScale = new Vector3(sx * pulse, pulse, 1f);
        }
        if (tagline != null)
        {
            int n = Mathf.Clamp(Mathf.FloorToInt((clock - 1.0f) * 32f), 0, Tagline.Length);
            bool typing = n < Tagline.Length;
            tagline.text = Tagline.Substring(0, n) + (typing && n > 0 ? "_" : "");
            float glow = typing ? 1f : 0.9f + 0.1f * Mathf.Sin(tt * 3f);
            tagline.color = new Color(1f, 1f, 1f, glow);
        }
    }

    void UpdateScoreboard(float dt, float time)
    {
        Image[][] pr = { pips0, pips1 };
        for (int k = 0; k < 2; k++)
        {
            if (pr[k] == null) continue;
            for (int i = 0; i < MaxPips && i < pr[k].Length; i++)
            {
                Image pip = pr[k][i];
                if (pip == null || !pip.gameObject.activeSelf) continue;
                pipPop[k, i] += dt;
                float kk = Mathf.Clamp01(pipPop[k, i] / 0.45f);
                float s = 1f + 0.9f * (1f - EaseOutQuad(kk));
                // the next shot to be taken by whoever is up pulses
                bool next = (k == turnRow) && (i + pipOffset == counts[k]);
                if (next)
                {
                    float p = 0.35f + 0.35f * (0.5f + 0.5f * Mathf.Sin(time * 6f));
                    pip.color = new Color(1f, 0.9f, 0.4f, p);
                    s *= 1f + 0.12f * Mathf.Sin(time * 6f);
                }
                pip.rectTransform.localScale = new Vector3(s, s, 1f);
            }
        }
        if (turnBars != null)
            for (int k = 0; k < turnBars.Length; k++)
            {
                if (turnBars[k] == null) continue;
                Color c = turnBars[k].color;
                c.a = Mathf.MoveTowards(c.a, k == turnRow ? 1f : 0.1f, dt * 6f);
                turnBars[k].color = c;
            }
    }

    static Color Heat(float u)
    {
        if (u < 0.5f) return Color.Lerp(new Color(0.25f, 0.95f, 0.45f), new Color(1f, 0.9f, 0.2f), u * 2f);
        return Color.Lerp(new Color(1f, 0.9f, 0.2f), new Color(1f, 0.25f, 0.18f), (u - 0.5f) * 2f);
    }

    void UpdatePower(float dt, float time)
    {
        if (powerGroup == null || segs == null) return;
        powerGroup.alpha = Mathf.MoveTowards(powerGroup.alpha, showPower ? 1f : 0f, dt * 4f);

        int lit = charging ? Mathf.CeilToInt(power01 * SegCount) : 0;
        int zoneFrom = Mathf.RoundToInt(sweetFrom * SegCount), zoneTo = Mathf.RoundToInt(sweetTo * SegCount);
        bool perfect = charging && power01 >= sweetFrom && power01 <= sweetTo;
        if (perfect && !wasPerfect) perfectPop = 0f;
        wasPerfect = perfect;
        perfectPop += dt;

        for (int i = 0; i < segs.Length; i++)
        {
            float u = i / (float)(segs.Length - 1);
            bool inZone = i >= zoneFrom && i <= zoneTo;
            Color c;
            float sy = 1f;
            if (i < lit)
            {
                c = inZone ? ZoneColor : Heat(u);
                if (i == lit - 1) { c = Color.Lerp(c, Color.white, 0.45f); sy = 1.3f; }
            }
            else
            {
                c = inZone ? new Color(ZoneColor.r, ZoneColor.g, ZoneColor.b, 0.28f) : new Color(1f, 1f, 1f, 0.12f);
            }
            segs[i].color = c;
            segs[i].rectTransform.localScale = new Vector3(1f, sy, 1f);
        }

        if (sweetBar != null)
        {
            float a = perfect ? 0.8f + 0.2f * Mathf.Sin(time * 20f) : 0.45f + 0.15f * Mathf.Sin(time * 4f);
            sweetBar.color = new Color(1f, 0.85f, 0.2f, a);
        }
        if (perfectText != null)
        {
            float pop = 1f + 0.5f * (1f - EaseOutQuad(Mathf.Clamp01(perfectPop / 0.3f)));
            perfectText.rectTransform.localScale = new Vector3(pop, pop, 1f);
            Color c = perfectText.color;
            c.a = Mathf.MoveTowards(c.a, perfect ? 1f : 0.35f, dt * 8f);
            perfectText.color = c;
        }
        if (powerPct != null)
        {
            powerPct.text = charging ? Mathf.RoundToInt(power01 * 100f).ToString() : "0";
            float shake = charging && power01 > 0.93f ? Mathf.Sin(time * 70f) * 3f : 0f;
            powerPct.rectTransform.anchoredPosition = new Vector2(shake, 0f);
        }
        if (powerBadge != null)
            powerBadge.color = charging ? Color.Lerp(new Color(0.1f, 0.2f, 0.12f, 0.95f), Heat(power01) * 0.55f, 0.8f) : new Color(0.04f, 0.06f, 0.12f, 0.95f);

        // curve meter
        if (curveMarker != null)
        {
            Vector2 p = curveMarker.rectTransform.anchoredPosition;
            p.x = Mathf.Lerp(p.x, CurveCentre + curve01 * CurveHalf, 1f - Mathf.Exp(-14f * dt));
            p.y = CurveY;
            curveMarker.rectTransform.anchoredPosition = p;
            bool curved = Mathf.Abs(curve01) > 0.05f;
            curveMarker.color = curved ? new Color(0.45f, 0.95f, 1f) : new Color(1f, 1f, 1f, 0.85f);
        }
        if (powerShotText != null)
        {
            float a = powerShot ? 0.75f + 0.25f * Mathf.Sin(time * 18f) : 0.35f;
            powerShotText.color = powerShot ? new Color(1f, 0.35f, 0.25f, a) : new Color(1f, 1f, 1f, a);
            powerShotText.text = powerShot ? "POWER SHOT!" : "HOLD RIGHT CLICK = POWER SHOT";
        }
        if (nervesText != null)
        {
            bool on = pressure01 > 0.01f && showPower;
            nervesText.gameObject.SetActive(on);
            if (on)
            {
                nervesText.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(time * 40f) * 4f * pressure01, 92f + Mathf.Sin(time * 33f) * 2f);
                nervesText.color = new Color(1f, 0.35f, 0.3f, 0.7f + 0.3f * Mathf.Sin(time * 8f));
            }
        }
        if (curveLabel != null)
        {
            int pct = Mathf.RoundToInt(Mathf.Abs(curve01) * 100f);
            curveLabel.text = pct < 5 ? "STRAIGHT" : (curve01 < 0 ? "LEFT " : "RIGHT ") + pct + "%";
        }
    }

    // ==================================================================
    // BUILD (called once by PenaltyGame.BuildUI when the scene is created)
    // ==================================================================
    static Text MakeText(string name, Transform parent, Font font, string text, int size, TextAnchor align, Vector2 anchor, Vector2 pivot, Vector2 pos, Color color)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Text t = go.AddComponent<Text>();
        t.font = font;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(1400f, size * 1.4f);
        Outline o = go.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.85f);
        o.effectDistance = new Vector2(Mathf.Max(2f, size * 0.03f), -Mathf.Max(2f, size * 0.03f));
        return t;
    }

    static Image MakeImage(string name, Transform parent, Color color, Sprite sprite, bool sliced)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        if (sprite != null)
        {
            img.sprite = sprite;
            if (sliced) img.type = Image.Type.Sliced;
        }
        return img;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    static readonly Vector2 C = new Vector2(0.5f, 0.5f);

    // collects everything that belongs to one menu page
    class ScreenBuilder
    {
        public GameObject root;
        public Font body, bold, title;
        public List<RectTransform> items = new List<RectTransform>();
        public List<CanvasGroup> groups = new List<CanvasGroup>();
        public List<Vector2> home = new List<Vector2>();
        public List<RectTransform> buttons = new List<RectTransform>();
        public List<Image> images = new List<Image>();
        public List<Color> colors = new List<Color>();
        public List<Text> labels = new List<Text>();

        public ScreenBuilder(Transform ui, string name, Color dim, Font body, Font bold, Font title)
        {
            this.body = body; this.bold = bold; this.title = title;
            root = new GameObject(name);
            root.transform.SetParent(ui, false);
            Stretch(root.AddComponent<RectTransform>());
            Image d = MakeImage("Dim", root.transform, dim, null, false);
            Stretch(d.rectTransform);
        }

        public RectTransform Add(RectTransform rt)
        {
            CanvasGroup cg = rt.gameObject.AddComponent<CanvasGroup>();
            cg.interactable = false;
            cg.blocksRaycasts = false;
            items.Add(rt);
            groups.Add(cg);
            home.Add(rt.anchoredPosition);
            return rt;
        }

        public Text Label(string name, string text, int size, Font font, Vector2 pos, Color color, TextAnchor align)
        {
            Text t = MakeText(name, root.transform, font, text, size, align, C, C, pos, color);
            Add(t.rectTransform);
            return t;
        }

        public Image Rect(string name, Vector2 pos, Vector2 size, Color color, Sprite sprite, bool sliced)
        {
            Image img = MakeImage(name, root.transform, color, sprite, sliced);
            Place(img.rectTransform, C, C, pos, size);
            Add(img.rectTransform);
            return img;
        }

        public RectTransform Button(string name, string label, Vector2 pos, Vector2 size, Color color, int fontSize, Color accent)
        {
            Image img = MakeImage(name, root.transform, color, ButtonSprite != null ? ButtonSprite : PanelSprite, true);
            Place(img.rectTransform, C, C, pos, size);
            Image bar = MakeImage("Accent", img.transform, accent, null, false);
            bar.rectTransform.anchorMin = new Vector2(0f, 0.15f);
            bar.rectTransform.anchorMax = new Vector2(0f, 0.85f);
            bar.rectTransform.pivot = new Vector2(0f, 0.5f);
            bar.rectTransform.anchoredPosition = new Vector2(14f, 0f);
            bar.rectTransform.sizeDelta = new Vector2(6f, 0f);
            Text t = MakeText("Label", img.transform, bold, label, fontSize, TextAnchor.MiddleCenter, C, C, Vector2.zero, Color.white);
            t.rectTransform.sizeDelta = size;
            Add(img.rectTransform);
            buttons.Add(img.rectTransform);
            images.Add(img);
            colors.Add(color);
            labels.Add(t);
            return img.rectTransform;
        }

        public MenuScreen Done()
        {
            MenuScreen s = new MenuScreen();
            s.root = root;
            s.items = items.ToArray();
            s.groups = groups.ToArray();
            s.home = home.ToArray();
            s.buttons = buttons.ToArray();
            s.images = images.ToArray();
            s.colors = colors.ToArray();
            s.labels = labels.ToArray();
            root.SetActive(false);
            return s;
        }
    }

    static readonly Color Gold = new Color(1f, 0.78f, 0.22f);
    static readonly Color Cyan = new Color(0.45f, 0.92f, 1f);
    static readonly Color NavyBtn = new Color(0.24f, 0.13f, 0.5f, 0.95f);
    static readonly Color GreenBtn = new Color(1f, 0.46f, 0.12f, 0.97f);

    public static Font AccentFont;

    // colour-blind mode: blue / orange instead of green / red (and misses drawn smaller)
    public static bool ColorBlind;
    static Color GoodColor { get { return ColorBlind ? new Color(0.3f, 0.65f, 1f) : new Color(0.25f, 0.95f, 0.45f); } }
    static Color BadColor { get { return ColorBlind ? new Color(1f, 0.62f, 0.1f) : new Color(1f, 0.3f, 0.28f); } }
    static Color ZoneColor { get { return ColorBlind ? new Color(0.35f, 0.8f, 1f) : new Color(0.35f, 1f, 0.5f); } }   // script font for the tagline (set by the editor tool)

    public static Hud Build(Transform ui, Font body, Font bold, Font title, float sweetFrom, float sweetTo)
    {
        Hud hud = ui.gameObject.AddComponent<Hud>();
        Font accent = AccentFont;
        hud.sweetFrom = sweetFrom;
        hud.sweetTo = sweetTo;
        List<GameObject> play = new List<GameObject>();

        // full-screen flash and cinematic bars sit behind everything else
        Image flash = MakeImage("Flash", ui, new Color(1f, 1f, 1f, 0f), null, false);
        Stretch(flash.rectTransform);
        flash.transform.SetAsFirstSibling();
        hud.flash = flash;
        Image top = MakeImage("BarTop", ui, Color.black, null, false);
        Place(top.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
        top.rectTransform.anchorMin = new Vector2(0f, 1f);
        top.rectTransform.anchorMax = new Vector2(1f, 1f);
        top.transform.SetAsFirstSibling();
        hud.barTop = top.rectTransform;
        Image bottom = MakeImage("BarBottom", ui, Color.black, null, false);
        Place(bottom.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), Vector2.zero, Vector2.zero);
        bottom.rectTransform.anchorMin = new Vector2(0f, 0f);
        bottom.rectTransform.anchorMax = new Vector2(1f, 0f);
        bottom.transform.SetAsFirstSibling();
        hud.barBottom = bottom.rectTransform;

        // ---- shootout scoreboard inside the score panel ----
        Transform panel = ui.Find("ScorePanel");
        if (panel != null)
        {
            play.Add(panel.gameObject);
            hud.pips0 = new Image[MaxPips];
            hud.pips1 = new Image[MaxPips];
            hud.turnBars = new Image[2];
            hud.scoreTexts = new Text[2];
            hud.nameTexts = new Text[2];
            string[] names = { "YOU", "CPU" };
            Color[] nameColors = { new Color(1f, 0.45f, 0.42f), new Color(0.55f, 0.82f, 1f) };
            for (int k = 0; k < 2; k++)
            {
                float rowTop = -(14f + k * 48f);
                Image bar = MakeImage("Turn" + k, panel, new Color(1f, 0.85f, 0.2f, 0.1f), null, false);
                Place(bar.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, rowTop - 4f), new Vector2(6f, 32f));
                hud.turnBars[k] = bar;

                Text label = MakeText("Name" + k, panel, bold, names[k], 28, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, rowTop - 3f), nameColors[k]);
                label.rectTransform.sizeDelta = new Vector2(150f, 38f);
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.verticalOverflow = VerticalWrapMode.Truncate;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 14;
                label.resizeTextMaxSize = 28;
                hud.nameTexts[k] = label;

                for (int i = 0; i < MaxPips; i++)
                {
                    Image pip = MakeImage("Pip" + k + "_" + i, panel, new Color(1f, 1f, 1f, 0.18f), CircleSprite, false);
                    Place(pip.rectTransform, new Vector2(0f, 1f), new Vector2(0.5f, 0.5f), new Vector2(210f + i * 34f, rowTop - 19f), new Vector2(24f, 24f));
                    if (k == 0) hud.pips0[i] = pip; else hud.pips1[i] = pip;
                }

                Text sc = MakeText("Score" + k, panel, bold, "0", 40, TextAnchor.UpperRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, rowTop - 2f), Color.white);
                sc.rectTransform.sizeDelta = new Vector2(70f, 48f);
                hud.scoreTexts[k] = sc;
            }
        }

        // ---- segmented power meter + curve meter ----
        GameObject pgo = new GameObject("PowerPanel");
        pgo.transform.SetParent(ui, false);
        RectTransform prt = pgo.AddComponent<RectTransform>();
        Place(prt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 34f), new Vector2(920f, 150f));
        hud.powerGroup = pgo.AddComponent<CanvasGroup>();
        hud.powerGroup.interactable = false;
        hud.powerGroup.blocksRaycasts = false;
        play.Add(pgo);

        Image pbg = MakeImage("Back", pgo.transform, new Color(0.03f, 0.05f, 0.1f, 0.78f), PanelSprite, true);
        Stretch(pbg.rectTransform);
        Image badge = MakeImage("Badge", pgo.transform, new Color(0.04f, 0.06f, 0.12f, 0.95f), CircleSprite, false);
        Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(68f, 6f), new Vector2(104f, 104f));
        hud.powerBadge = badge;
        Text pct = MakeText("Percent", badge.transform, bold, "0", 46, TextAnchor.MiddleCenter, C, C, Vector2.zero, new Color(1f, 0.95f, 0.6f));
        pct.rectTransform.sizeDelta = new Vector2(100f, 60f);
        hud.powerPct = pct;
        Text plabel = MakeText("PowerLabel", pgo.transform, bold, "POWER", 20, TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(138f, -16f), new Color(1f, 1f, 1f, 0.7f));
        plabel.rectTransform.sizeDelta = new Vector2(200f, 28f);
        hud.powerLabel = plabel;

        hud.segs = new Image[SegCount];
        float segLeft = 138f;
        float segY = 12f;
        for (int i = 0; i < SegCount; i++)
        {
            Image seg = MakeImage("Seg" + i, pgo.transform, new Color(1f, 1f, 1f, 0.12f), PanelSprite, true);
            Place(seg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(segLeft + i * 25f, segY), new Vector2(19f, 42f));
            hud.segs[i] = seg;
        }
        int zf = Mathf.RoundToInt(sweetFrom * SegCount), zt = Mathf.RoundToInt(sweetTo * SegCount);
        float zx0 = segLeft + zf * 25f, zx1 = segLeft + zt * 25f + 19f;
        Image sweet = MakeImage("SweetBar", pgo.transform, new Color(1f, 0.85f, 0.2f, 0.5f), PanelSprite, true);
        Place(sweet.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(zx0, segY - 30f), new Vector2(zx1 - zx0, 7f));
        hud.sweetBar = sweet;
        Text perfect = MakeText("Perfect", pgo.transform, bold, "PERFECT", 22, TextAnchor.MiddleCenter, new Vector2(0f, 0.5f), C, new Vector2((zx0 + zx1) * 0.5f, segY + 40f), new Color(1f, 0.85f, 0.2f, 0.35f));
        perfect.rectTransform.sizeDelta = new Vector2(240f, 28f);
        hud.perfectText = perfect;

        Text curveName = MakeText("CurveName", pgo.transform, bold, "CURVE  (WHEEL / A D)", 18, TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(138f, CurveY), new Color(1f, 1f, 1f, 0.7f));
        curveName.rectTransform.sizeDelta = new Vector2(250f, 26f);
        Image track = MakeImage("CurveTrack", pgo.transform, new Color(1f, 1f, 1f, 0.18f), PanelSprite, true);
        Place(track.rectTransform, new Vector2(0f, 0.5f), C, new Vector2(CurveCentre, CurveY), new Vector2(CurveHalf * 2f, 8f));
        Image tick = MakeImage("CurveCentre", pgo.transform, new Color(1f, 1f, 1f, 0.5f), null, false);
        Place(tick.rectTransform, new Vector2(0f, 0.5f), C, new Vector2(CurveCentre, CurveY), new Vector2(3f, 20f));
        Image marker = MakeImage("CurveMarker", pgo.transform, Color.white, CircleSprite, false);
        Place(marker.rectTransform, new Vector2(0f, 0.5f), C, new Vector2(CurveCentre, CurveY), new Vector2(22f, 22f));
        hud.curveMarker = marker;
        Text cl = MakeText("CurveValue", pgo.transform, bold, "STRAIGHT", 18, TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(CurveCentre + CurveHalf + 22f, CurveY), new Color(0.45f, 0.95f, 1f));
        cl.rectTransform.sizeDelta = new Vector2(160f, 26f);
        hud.curveLabel = cl;
        Text ps = MakeText("PowerShot", pgo.transform, bold, "HOLD RIGHT CLICK = POWER SHOT", 18, TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -16f), new Color(1f, 1f, 1f, 0.35f));
        ps.rectTransform.sizeDelta = new Vector2(420f, 26f);
        hud.powerShotText = ps;
        Text nv = MakeText("Nerves", pgo.transform, title, "NERVES!", 34, TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), C, new Vector2(0f, 92f), new Color(1f, 0.35f, 0.3f));
        nv.rectTransform.sizeDelta = new Vector2(400f, 50f);
        nv.gameObject.SetActive(false);
        hud.nervesText = nv;

        Transform ret = ui.Find("Reticle");
        if (ret != null) { hud.reticle = ret.GetComponent<Image>(); play.Add(ret.gameObject); }
        Transform hintT = ui.Find("Hint");
        if (hintT != null) { hud.hint = hintT.GetComponent<Text>(); play.Add(hintT.gameObject); }
        Transform msg = ui.Find("Message");
        if (msg != null) play.Add(msg.gameObject);
        hud.playHud = play.ToArray();

        // ---- title card ----
        hud.titleMain = MakeText("TitleMain", ui, title, "SHOOTOUT", 150, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 60f), new Color(1f, 0.85f, 0.2f, 0f));
        hud.titleSub = MakeText("TitleSub", ui, bold, "YOU  VS  CPU", 48, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -60f), new Color(1f, 1f, 1f, 0f));
        hud.titleMain.gameObject.SetActive(false);
        hud.titleSub.gameObject.SetActive(false);

        // ================== MENU SCREENS ==================
        hud.screens = new MenuScreen[14];

        // ---- 0: main menu ----
        ScreenBuilder m = new ScreenBuilder(ui, "MainMenu", new Color(0.02f, 0.04f, 0.1f, 0.18f), body, bold, title);
        // logo (DOTween drops the root in; the child floats and has a masked shine) and the typed-out tagline
        GameObject lr = new GameObject("LogoRoot");
        lr.transform.SetParent(m.root.transform, false);
        RectTransform lrt = lr.AddComponent<RectTransform>();
        Place(lrt, C, C, new Vector2(0f, 300f), new Vector2(760f, 400f));
        hud.logoRoot = lrt;
        if (LogoSprite != null)
        {
            Image li = MakeImage("Logo", lr.transform, Color.white, LogoSprite, false);
            li.preserveAspect = true;
            Place(li.rectTransform, C, C, Vector2.zero, new Vector2(760f, 400f));
            li.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            Image shine = MakeImage("Shine", li.transform, new Color(1f, 1f, 1f, 0.45f), null, false);
            Place(shine.rectTransform, C, C, new Vector2(-1100f, 0f), new Vector2(120f, 900f));
            shine.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -20f);
            hud.logo = li.rectTransform;
            hud.logoShine = shine.rectTransform;
        }
        else
        {
            Text tt = MakeText("Logo", lr.transform, title, "TOPBINS", 200, TextAnchor.MiddleCenter, C, C, Vector2.zero, Gold);
            hud.logo = tt.rectTransform;
        }
        // slogan banner: gold border, dark purple plate, bold white text with an orange shadow
        Image tgBorder = MakeImage("TaglineFrame", m.root.transform, Gold, PanelSprite, true);
        Place(tgBorder.rectTransform, C, C, new Vector2(0f, 75f), new Vector2(940f, 78f));
        Image tgPlate = MakeImage("Plate", tgBorder.transform, new Color(0.13f, 0.06f, 0.3f, 0.97f), PanelSprite, true);
        Stretch(tgPlate.rectTransform);
        tgPlate.rectTransform.offsetMin = new Vector2(5f, 5f);
        tgPlate.rectTransform.offsetMax = new Vector2(-5f, -5f);
        Image tgStripe = MakeImage("Stripe", tgPlate.transform, new Color(1f, 1f, 1f, 0.07f), null, false);
        tgStripe.rectTransform.anchorMin = new Vector2(0f, 0.5f);
        tgStripe.rectTransform.anchorMax = new Vector2(1f, 1f);
        tgStripe.rectTransform.offsetMin = Vector2.zero;
        tgStripe.rectTransform.offsetMax = Vector2.zero;
        hud.taglineFrame = tgBorder.rectTransform;
        hud.tagline = MakeText("Tagline", tgBorder.transform, title, "", 34, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 1f), Color.white);
        hud.tagline.rectTransform.sizeDelta = new Vector2(920f, 70f);
        Shadow tgShadow = hud.tagline.gameObject.AddComponent<Shadow>();
        tgShadow.effectColor = new Color(1f, 0.45f, 0.1f, 1f);
        tgShadow.effectDistance = new Vector2(3f, -4f);
        m.Button("PlayButton", "PLAY", new Vector2(0f, -30f), new Vector2(600f, 104f), GreenBtn, 56, Gold);                         // 0
        m.Button("DailyButton", "DAILY CHALLENGE", new Vector2(-155f, -145f), new Vector2(295f, 82f), NavyBtn, 26, Cyan);          // 1
        m.Button("LockerButton", "LOCKER ROOM", new Vector2(155f, -145f), new Vector2(295f, 82f), NavyBtn, 26, Cyan);             // 2
        m.Button("StatsButton", "CAREER STATS", new Vector2(-155f, -240f), new Vector2(295f, 82f), NavyBtn, 26, Gold);            // 3
        m.Button("SettingsButton", "SETTINGS", new Vector2(155f, -240f), new Vector2(295f, 82f), NavyBtn, 26, Gold);              // 4
        m.Button("QuitButton", "QUIT", new Vector2(0f, -330f), new Vector2(300f, 64f), new Color(0.3f, 0.08f, 0.14f, 0.95f), 26, new Color(1f, 0.4f, 0.38f)); // 5
        hud.dailyText = m.Label("Daily", "", 24, body, new Vector2(0f, -405f), Cyan, TextAnchor.MiddleCenter);
        m.Label("Footer", "A game by SHELDON070      |      Stadium: \"low-poly football stadium\" by Midox (CC BY)", 20, body, new Vector2(0f, -480f), new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
        hud.screens[ScreenMain] = m.Done();

        // ---- 1: match options (mode, difficulty, shots) ----
        ScreenBuilder s = new ScreenBuilder(ui, "OptionsScreen", new Color(0.06f, 0.03f, 0.16f, 0.5f), body, bold, title);
        s.Label("Title", "MATCH OPTIONS", 110, title, new Vector2(0f, 330f), Gold, TextAnchor.MiddleCenter);
        s.Button("ModeRow", "MODE", new Vector2(0f, 160f), new Vector2(820f, 96f), new Color(0.35f, 0.2f, 0.05f, 0.95f), 40, Gold);   // 0
        s.Button("DifficultyRow", "DIFFICULTY", new Vector2(0f, 40f), new Vector2(820f, 96f), NavyBtn, 40, Gold);                      // 1
        s.Button("ShotsRow", "SHOTS EACH", new Vector2(0f, -80f), new Vector2(820f, 96f), NavyBtn, 40, Gold);                          // 2
        s.Button("NextButton", "NEXT", new Vector2(0f, -215f), new Vector2(560f, 100f), GreenBtn, 48, Gold);                            // 3
        s.Button("BackButton", "BACK", new Vector2(0f, -315f), new Vector2(300f, 64f), NavyBtn, 30, new Color(1f, 1f, 1f, 0.6f));       // 4
        hud.setupSummary = s.Label("Tip", "Click the left or right side of a row to change it", 26, body, new Vector2(0f, -400f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        hud.screens[ScreenSetup] = s.Done();

        // ---- 6: choose your player (shirt + names) ----
        ScreenBuilder pl = new ScreenBuilder(ui, "PlayersScreen", new Color(0.06f, 0.03f, 0.16f, 0.5f), body, bold, title);
        pl.Label("Title", "CHOOSE YOUR PLAYER", 90, title, new Vector2(0f, 420f), Gold, TextAnchor.MiddleCenter);
        pl.Label("Sub", "The other shirt is your opponent - and keeps goal when you shoot", 28, body, new Vector2(0f, 352f), new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter);
        hud.cardRings = new Image[2];
        hud.cardTags = new Text[2];
        hud.nameLabels = new Text[2];
        Color[] kit = { new Color(0.95f, 0.18f, 0.18f), new Color(0.5f, 0.78f, 1f) };
        string[] kitName = { "RED KIT", "SKY BLUE KIT" };
        string[] kitNum = { "7", "10" };
        Vector2[] cardPos = { new Vector2(-250f, 110f), new Vector2(250f, 110f) };
        for (int i = 0; i < 2; i++)
            hud.cardRings[i] = pl.Rect("Ring" + i, cardPos[i], new Vector2(382f, 402f), Gold, PanelSprite, true);
        for (int i = 0; i < 2; i++)     // buttons 0, 1
        {
            RectTransform card = pl.Button("Card" + kitNum[i], "", cardPos[i], new Vector2(360f, 380f), new Color(kit[i].r * 0.28f, kit[i].g * 0.28f, kit[i].b * 0.28f, 0.96f), 10, kit[i]);
            Text num = MakeText("Number", card, title, kitNum[i], 220, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 45f), kit[i]);
            num.rectTransform.sizeDelta = new Vector2(360f, 260f);
            Text kn = MakeText("Kit", card, bold, kitName[i], 30, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -100f), Color.white);
            kn.rectTransform.sizeDelta = new Vector2(360f, 44f);
            hud.cardTags[i] = MakeText("Tag", card, bold, "YOU", 32, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -148f), Gold);
            hud.cardTags[i].rectTransform.sizeDelta = new Vector2(360f, 44f);
        }
        hud.nameLabels[0] = pl.Label("NameLabelA", "YOUR NAME", 22, bold, new Vector2(-250f, -120f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        hud.nameLabels[1] = pl.Label("NameLabelB", "OPPONENT NAME", 22, bold, new Vector2(250f, -120f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        Color field = new Color(0.05f, 0.08f, 0.18f, 0.95f);
        pl.Button("NameYou", "PLAYER", new Vector2(-250f, -170f), new Vector2(380f, 64f), field, 32, new Color(1f, 1f, 1f, 0.6f));      // 2
        pl.Button("NameCpu", "CPU", new Vector2(250f, -170f), new Vector2(380f, 64f), field, 32, new Color(1f, 1f, 1f, 0.6f));        // 3
        pl.Button("StartButton", "START MATCH", new Vector2(0f, -285f), new Vector2(560f, 100f), GreenBtn, 48, Gold);                 // 4
        pl.Button("BackButton", "BACK", new Vector2(0f, -385f), new Vector2(300f, 62f), NavyBtn, 28, new Color(1f, 1f, 1f, 0.6f));   // 5
        pl.Button("HairButton", "HAIR", new Vector2(-560f, -285f), new Vector2(420f, 70f), NavyBtn, 28, Cyan);           // 6
        pl.Button("SkinButton", "LOOK", new Vector2(560f, -285f), new Vector2(420f, 70f), new Color(0.35f, 0.2f, 0.05f, 0.95f), 28, Gold); // 7
        pl.Label("Tip", "Click a name box and type.  ENTER when done.", 24, body, new Vector2(0f, -465f), new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
        hud.screens[ScreenPlayers] = pl.Done();

        // ---- 2: settings ----
        ScreenBuilder t = new ScreenBuilder(ui, "SettingsScreen", new Color(0.06f, 0.03f, 0.16f, 0.5f), body, bold, title);
        t.Label("Title", "SETTINGS", 90, title, new Vector2(0f, 445f), Gold, TextAnchor.MiddleCenter);
        string[] rows = { "VOLUME", "QUALITY", "AIM SENSITIVITY", "INVERT AIM", "HINTS", "COLOUR-BLIND MODE", "RELAXED MODE", "RUMBLE / VIBRATION" };
        for (int i = 0; i < rows.Length; i++)   // 0..7
            t.Button("Row" + i, rows[i], new Vector2(0f, 350f - i * 72f), new Vector2(900f, 62f), NavyBtn, 30, Gold);
        t.Button("ControlsButton", "CONTROLS", new Vector2(-305f, -250f), new Vector2(290f, 70f), NavyBtn, 28, Gold);   // 8
        t.Button("TutorialButton", "HOW TO PLAY", new Vector2(0f, -250f), new Vector2(290f, 70f), NavyBtn, 28, Gold);   // 9
        t.Button("BackButton", "BACK", new Vector2(0f, -350f), new Vector2(360f, 76f), GreenBtn, 36, Gold);             // 10
        t.Button("ResetButton", "RESET PROGRESS", new Vector2(305f, -250f), new Vector2(290f, 70f), new Color(0.3f, 0.08f, 0.14f, 0.95f), 26, new Color(1f, 0.4f, 0.38f)); // 11
        t.Label("Tip", "Click the left or right side of a row to change it.  Gamepad: left stick + A,  B = back", 24, body, new Vector2(0f, -435f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        hud.screens[ScreenSettings] = t.Done();

        // ---- 5: controls (rebindable keys) ----
        ScreenBuilder ctl = new ScreenBuilder(ui, "ControlsScreen", new Color(0.02f, 0.04f, 0.1f, 0.7f), body, bold, title);
        ctl.Label("Title", "CONTROLS", 96, title, new Vector2(0f, 440f), Gold, TextAnchor.MiddleCenter);
        ctl.Label("HeadKey", "KEY", 24, bold, new Vector2(70f, 365f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        ctl.Label("HeadAlt", "ALTERNATE", 24, bold, new Vector2(300f, 365f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        string[] acts = { "CURVE LEFT", "CURVE RIGHT", "KEEPER LEFT", "KEEPER RIGHT", "KEEPER JUMP", "KEEPER DIVE", "PAUSE" };
        hud.bindTexts = new Text[acts.Length * 2];
        for (int i = 0; i < acts.Length; i++)     // buttons 0 - 6
        {
            RectTransform row = ctl.Button("Bind" + i, acts[i], new Vector2(0f, 300f - i * 74f), new Vector2(900f, 64f), NavyBtn, 28, Gold);
            Text lbl = row.Find("Label").GetComponent<Text>();
            lbl.alignment = TextAnchor.MiddleLeft;
            lbl.rectTransform.sizeDelta = new Vector2(840f, 64f);
            for (int slot = 0; slot < 2; slot++)
            {
                Text b = MakeText("Key" + slot, row, bold, "-", 28, TextAnchor.MiddleCenter, C, C, new Vector2(slot == 0 ? 70f : 300f, 0f), Color.white);
                b.rectTransform.sizeDelta = new Vector2(220f, 60f);
                hud.bindTexts[i * 2 + slot] = b;
            }
        }
        ctl.Label("Mouse", "MOUSE:  aim     HOLD + RELEASE LEFT CLICK:  shoot     WHEEL:  curve     LEFT CLICK (1 player):  dive at the reticle", 22, body,
                new Vector2(0f, -232f), new Color(1f, 1f, 1f, 0.75f), TextAnchor.MiddleCenter);
        ctl.Button("ResetButton", "RESET DEFAULTS", new Vector2(-200f, -320f), new Vector2(360f, 76f), NavyBtn, 30, new Color(1f, 0.4f, 0.38f));   // 7
        ctl.Button("BackButton", "BACK", new Vector2(200f, -320f), new Vector2(360f, 76f), GreenBtn, 34, Gold);                                    // 8
        ctl.Label("Tip", "Click a key, then press the new key.   ESC cancels,  DELETE clears an alternate key.   ESC always pauses too.", 22, body,
                new Vector2(0f, -410f), new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
        hud.screens[ScreenControls] = ctl.Done();

        // ---- 3: pause ----
        ScreenBuilder p = new ScreenBuilder(ui, "PauseScreen", new Color(0.02f, 0.03f, 0.08f, 0.7f), body, bold, title);
        p.Rect("Card", new Vector2(0f, -20f), new Vector2(720f, 800f), new Color(0.04f, 0.07f, 0.16f, 0.92f), PanelSprite, true);
        p.Label("Title", "PAUSED", 120, title, new Vector2(0f, 270f), Gold, TextAnchor.MiddleCenter);
        hud.pauseScore = p.Label("Score", "", 44, bold, new Vector2(0f, 170f), Color.white, TextAnchor.MiddleCenter);
        p.Button("ResumeButton", "RESUME", new Vector2(0f, 60f), new Vector2(540f, 90f), GreenBtn, 42, Gold);
        p.Button("RestartButton", "RESTART MATCH", new Vector2(0f, -46f), new Vector2(540f, 84f), NavyBtn, 34, Gold);
        p.Button("VolumeRow", "VOLUME", new Vector2(0f, -146f), new Vector2(540f, 84f), NavyBtn, 34, Gold);
        p.Button("MenuButton", "MAIN MENU", new Vector2(0f, -246f), new Vector2(540f, 84f), NavyBtn, 34, new Color(1f, 0.4f, 0.38f));
        p.Label("Tip", "Press ESC to resume", 24, body, new Vector2(0f, -340f), new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
        hud.screens[ScreenPause] = p.Done();

        // ---- 4: win / lose ----
        ScreenBuilder e = new ScreenBuilder(ui, "EndScreen", new Color(0.02f, 0.07f, 0.12f, 0.72f), body, bold, title);
        hud.endDim = e.root.transform.Find("Dim").GetComponent<Image>();
        hud.endTitle = e.Label("Result", "YOU WIN!", 200, title, new Vector2(0f, 300f), Gold, TextAnchor.MiddleCenter);
        hud.endScore = e.Label("Score", "0  -  0", 96, bold, new Vector2(0f, 175f), Color.white, TextAnchor.MiddleCenter);
        hud.endSub = e.Label("Sub", "", 32, body, new Vector2(0f, 105f), new Color(1f, 1f, 1f, 0.8f), TextAnchor.MiddleCenter);
        hud.endNames = new Text[2];
        hud.endScores = new Text[2];
        hud.endPips0 = new Image[MaxPips];
        hud.endPips1 = new Image[MaxPips];
        for (int k = 0; k < 2; k++)
        {
            float y = 38f - k * 52f;
            Text nm = e.Label("EndName" + k, k == 0 ? "YOU" : "CPU", 30, bold, new Vector2(-330f, y), k == 0 ? new Color(1f, 0.55f, 0.5f) : new Color(0.55f, 0.82f, 1f), TextAnchor.MiddleRight);
            nm.rectTransform.sizeDelta = new Vector2(200f, 40f);
            nm.rectTransform.pivot = new Vector2(1f, 0.5f);
            nm.rectTransform.anchoredPosition = new Vector2(-240f, y);
            e.home[e.items.IndexOf(nm.rectTransform)] = nm.rectTransform.anchoredPosition;
            hud.endNames[k] = nm;
            for (int i = 0; i < MaxPips; i++)
            {
                Image pip = MakeImage("EndPip" + k + "_" + i, e.root.transform, new Color(1f, 1f, 1f, 0.18f), CircleSprite, false);
                Place(pip.rectTransform, C, C, new Vector2(-200f + i * 42f, y), new Vector2(28f, 28f));
                if (k == 0) hud.endPips0[i] = pip; else hud.endPips1[i] = pip;
            }
            Text es = e.Label("EndScore" + k, "0", 40, bold, new Vector2(270f, y), Color.white, TextAnchor.MiddleLeft);
            es.rectTransform.pivot = new Vector2(0f, 0.5f);
            es.rectTransform.sizeDelta = new Vector2(80f, 50f);
            es.rectTransform.anchoredPosition = new Vector2(250f, y);
            e.home[e.items.IndexOf(es.rectTransform)] = es.rectTransform.anchoredPosition;
            hud.endScores[k] = es;
        }
        hud.endExtra = e.Label("Extra", "", 28, bold, new Vector2(0f, -68f), Cyan, TextAnchor.MiddleCenter);
        e.Button("AgainButton", "PLAY AGAIN", new Vector2(0f, -150f), new Vector2(580f, 96f), GreenBtn, 46, Gold);
        e.Button("SetupButton", "CHANGE PLAYER", new Vector2(0f, -258f), new Vector2(580f, 80f), NavyBtn, 34, Gold);
        e.Button("MenuButton", "MAIN MENU", new Vector2(0f, -352f), new Vector2(580f, 80f), NavyBtn, 34, new Color(1f, 0.4f, 0.38f));
        hud.screens[ScreenEnd] = e.Done();

        // ---- 7: tournament trophy ----
        ScreenBuilder tr = new ScreenBuilder(ui, "TrophyScreen", new Color(0.02f, 0.05f, 0.12f, 0.7f), body, bold, title);
        Image glow = MakeImage("Glow", tr.root.transform, new Color(1f, 0.8f, 0.3f, 0.35f), CircleSprite, false);
        Place(glow.rectTransform, C, C, new Vector2(0f, 60f), new Vector2(700f, 700f));
        hud.trophyGlow = glow.rectTransform;
        if (TrophySprite != null)
        {
            Image cup = MakeImage("Trophy", tr.root.transform, Color.white, TrophySprite, false);
            Place(cup.rectTransform, C, C, new Vector2(0f, 60f), new Vector2(460f, 460f));
            cup.preserveAspect = true;
            hud.trophyImg = cup.rectTransform;
            hud.trophyImage = cup;
        }
        hud.trophyTitle = tr.Label("Title", "CHAMPIONS!", 120, title, new Vector2(0f, 410f), Gold, TextAnchor.MiddleCenter);
        hud.trophySub = tr.Label("Sub", "", 40, bold, new Vector2(0f, -220f), Color.white, TextAnchor.MiddleCenter);
        tr.Button("MenuButton", "MAIN MENU", new Vector2(-300f, -350f), new Vector2(500f, 96f), NavyBtn, 40, Gold);      // 0
        tr.Button("AgainButton", "NEW TOURNAMENT", new Vector2(300f, -350f), new Vector2(500f, 96f), GreenBtn, 40, Gold); // 1
        hud.screens[ScreenTrophy] = tr.Done();

        // ---- 8: career stats ----
        ScreenBuilder stx = new ScreenBuilder(ui, "StatsScreen", new Color(0.06f, 0.03f, 0.16f, 0.6f), body, bold, title);
        stx.Label("Title", "CAREER STATS", 100, title, new Vector2(0f, 420f), Gold, TextAnchor.MiddleCenter);
        stx.Rect("Card", new Vector2(0f, 0f), new Vector2(1500f, 640f), new Color(0.05f, 0.03f, 0.14f, 0.85f), PanelSprite, true);
        hud.statNames = new Text[18];
        hud.statValues = new Text[18];
        for (int i = 0; i < 18; i++)
        {
            int col = i / 9, row = i % 9;
            float x0 = col == 0 ? -690f : 60f;
            float y0 = 268f - row * 64f;
            Text n = stx.Label("StatName" + i, "", 30, bold, new Vector2(x0, y0), Color.white, TextAnchor.MiddleLeft);
            n.rectTransform.pivot = new Vector2(0f, 0.5f);
            n.rectTransform.sizeDelta = new Vector2(480f, 50f);
            n.rectTransform.anchoredPosition = new Vector2(x0, y0);
            stx.home[stx.items.IndexOf(n.rectTransform)] = n.rectTransform.anchoredPosition;
            Text v = stx.Label("StatValue" + i, "0", 40, title, new Vector2(x0 + 620f, y0), Gold, TextAnchor.MiddleRight);
            v.rectTransform.pivot = new Vector2(1f, 0.5f);
            v.rectTransform.sizeDelta = new Vector2(160f, 56f);
            v.rectTransform.anchoredPosition = new Vector2(x0 + 630f, y0);
            stx.home[stx.items.IndexOf(v.rectTransform)] = v.rectTransform.anchoredPosition;
            hud.statNames[i] = n;
            hud.statValues[i] = v;
        }
        stx.Button("BackButton", "BACK", new Vector2(-220f, -400f), new Vector2(360f, 80f), GreenBtn, 36, Gold);           // 0
        stx.Button("AchButton", "ACHIEVEMENTS", new Vector2(220f, -400f), new Vector2(400f, 80f), NavyBtn, 32, Gold);       // 1
        hud.screens[ScreenStats] = stx.Done();

        // ---- 9: locker room (unlockables) ----
        ScreenBuilder lk = new ScreenBuilder(ui, "LockerScreen", new Color(0.06f, 0.03f, 0.16f, 0.6f), body, bold, title);
        lk.Label("Title", "LOCKER ROOM", 100, title, new Vector2(0f, 430f), Gold, TextAnchor.MiddleCenter);
        lk.Label("Sub", "Click an unlocked ball or kit to wear it.  Skies and celebrations switch on by themselves.", 24, body, new Vector2(0f, 360f), new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleCenter);
        hud.lockerNames = new Text[13];
        hud.lockerStatus = new Text[13];
        for (int i = 0; i < 13; i++)     // buttons 0 - 12
        {
            int col = i % 4, row = i / 4;
            Vector2 pos = new Vector2(-570f + col * 380f, 250f - row * 140f);
            RectTransform card = lk.Button("Item" + i, "", pos, new Vector2(360f, 120f), NavyBtn, 10, Cyan);
            Text nm = MakeText("Name", card, bold, "", 28, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 18f), Color.white);
            nm.rectTransform.sizeDelta = new Vector2(340f, 40f);
            Text st = MakeText("Status", card, body, "", 20, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -24f), Color.white);
            st.rectTransform.sizeDelta = new Vector2(340f, 30f);
            hud.lockerNames[i] = nm;
            hud.lockerStatus[i] = st;
        }
        lk.Button("BackButton", "BACK", new Vector2(0f, -420f), new Vector2(360f, 80f), GreenBtn, 36, Gold);   // 13
        hud.screens[ScreenLocker] = lk.Done();

        // ---- 10: career hub ----
        ScreenBuilder cr = new ScreenBuilder(ui, "CareerScreen", new Color(0.06f, 0.03f, 0.16f, 0.6f), body, bold, title);
        cr.Label("Title", "CAREER", 90, title, new Vector2(0f, 440f), Gold, TextAnchor.MiddleCenter);
        hud.careerClub = cr.Label("Club", "", 72, title, new Vector2(0f, 335f), Color.white, TextAnchor.MiddleCenter);
        hud.careerInfo = cr.Label("Info", "", 30, bold, new Vector2(0f, 262f), Color.white, TextAnchor.MiddleCenter);
        hud.careerNext = cr.Label("Next", "", 30, bold, new Vector2(0f, 214f), Cyan, TextAnchor.MiddleCenter);
        cr.Rect("LadderCard", new Vector2(0f, 30f), new Vector2(1100f, 300f), new Color(0.05f, 0.03f, 0.14f, 0.85f), PanelSprite, true);
        cr.Label("LadderTitle", "THE LADDER", 26, bold, new Vector2(0f, 158f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        hud.careerLadder = new Text[5];
        hud.careerLadderBars = new Image[5];
        for (int i = 0; i < 5; i++)
        {
            float y = 112f - i * 50f;
            hud.careerLadderBars[i] = cr.Rect("Rung" + i, new Vector2(0f, y), new Vector2(1040f, 44f), new Color(0.05f, 0.03f, 0.14f, 0.7f), PanelSprite, true);
            hud.careerLadder[i] = cr.Label("RungText" + i, "", 28, bold, new Vector2(0f, y), Color.white, TextAnchor.MiddleCenter);
        }
        hud.careerOffer = cr.Label("Offer", "", 34, title, new Vector2(0f, -160f), Gold, TextAnchor.MiddleCenter);
        cr.Button("PlayButton", "PLAY MATCH", new Vector2(0f, -255f), new Vector2(520f, 90f), GreenBtn, 40, Gold);       // 0
        cr.Button("AcceptButton", "SIGN FOR THEM", new Vector2(-260f, -255f), new Vector2(480f, 90f), GreenBtn, 36, Gold); // 1
        cr.Button("StayButton", "STAY LOYAL", new Vector2(260f, -255f), new Vector2(480f, 90f), NavyBtn, 36, Gold);         // 2
        cr.Button("NewButton", "NEW CAREER", new Vector2(-220f, -375f), new Vector2(400f, 74f), NavyBtn, 30, Gold);         // 3
        cr.Button("BackButton", "BACK", new Vector2(220f, -375f), new Vector2(400f, 74f), GreenBtn, 32, Gold);              // 4
        cr.Label("Tip", "Win 2 of your 3 matches in a season to earn a transfer to a bigger club.", 24, body, new Vector2(0f, -455f), new Color(1f, 1f, 1f, 0.6f), TextAnchor.MiddleCenter);
        hud.screens[ScreenCareer] = cr.Done();

        // ---- 11: choose a mode ----
        ScreenBuilder md = new ScreenBuilder(ui, "ModesScreen", new Color(0.06f, 0.03f, 0.16f, 0.6f), body, bold, title);
        md.Label("Title", "CHOOSE A MODE", 100, title, new Vector2(0f, 420f), Gold, TextAnchor.MiddleCenter);
        string[] modeNames = { "1 PLAYER", "2 PLAYERS", "CUP", "CAREER", "FREE KICKS", "KEEPER CHALLENGE" };
        string[] modeDesc =
        {
            "You against the CPU.\nShoot, then go in goal.",
            "Couch shootout with a friend.\nMouse, keyboard or two pads.",
            "Three knockout rounds.\nSudbury, Ontario and World Cups.",
            "Start at Sudbury Rovers.\nEarn transfers to bigger clubs.",
            "5 free kicks from outside the box.\nBeat the wall and the keeper.",
            "You're in goal for 10 penalties.\nHow many can you save?"
        };
        for (int i = 0; i < 6; i++)   // 0..5
        {
            Vector2 mp = new Vector2(-575f + (i % 3) * 575f, 200f - (i / 3) * 255f);
            Color cc = i == 3 ? new Color(0.35f, 0.2f, 0.05f, 0.95f) : (i >= 4 ? new Color(0.06f, 0.28f, 0.3f, 0.95f) : NavyBtn);
            RectTransform card = md.Button("Mode" + i, "", mp, new Vector2(545f, 230f), cc, 30, Gold);
            Text name = MakeText("Name", card, title, modeNames[i], i == 5 ? 46 : 58, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 52f), i == 3 ? Gold : Color.white);
            name.rectTransform.sizeDelta = new Vector2(530f, 80f);
            Text desc = MakeText("Desc", card, body, modeDesc[i], 26, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -40f), new Color(1f, 1f, 1f, 0.8f));
            desc.rectTransform.sizeDelta = new Vector2(520f, 90f);
        }
        md.Button("BackButton", "BACK", new Vector2(0f, -360f), new Vector2(360f, 80f), GreenBtn, 36, Gold);   // 6
        hud.screens[ScreenModes] = md.Done();

        // ---- 12: achievements ----
        ScreenBuilder ac = new ScreenBuilder(ui, "AchievementsScreen", new Color(0.06f, 0.03f, 0.16f, 0.65f), body, bold, title);
        ac.Label("Title", "ACHIEVEMENTS", 90, title, new Vector2(0f, 440f), Gold, TextAnchor.MiddleCenter);
        hud.achCount = ac.Label("Count", "", 30, bold, new Vector2(0f, 372f), Cyan, TextAnchor.MiddleCenter);
        hud.achNames = new Text[16];
        hud.achDescs = new Text[16];
        hud.achCards = new Image[16];
        for (int i = 0; i < 16; i++)
        {
            int col = i % 4, row = i / 4;
            Vector2 cellPos = new Vector2(-645f + col * 430f, 270f - row * 150f);
            hud.achCards[i] = ac.Rect("Ach" + i, cellPos, new Vector2(410f, 135f), new Color(0.05f, 0.03f, 0.14f, 0.85f), PanelSprite, true);
            Text an = MakeText("Name", hud.achCards[i].transform, bold, "", 28, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 26f), Gold);
            an.rectTransform.sizeDelta = new Vector2(400f, 40f);
            an.resizeTextForBestFit = true; an.resizeTextMinSize = 16; an.resizeTextMaxSize = 28;
            an.horizontalOverflow = HorizontalWrapMode.Wrap;
            Text ad = MakeText("Desc", hud.achCards[i].transform, body, "", 22, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -22f), Color.white);
            ad.rectTransform.sizeDelta = new Vector2(390f, 56f);
            ad.horizontalOverflow = HorizontalWrapMode.Wrap;
            hud.achNames[i] = an;
            hud.achDescs[i] = ad;
        }
        ac.Button("BackButton", "BACK", new Vector2(0f, -400f), new Vector2(360f, 80f), GreenBtn, 36, Gold);   // 0
        hud.screens[ScreenAchievements] = ac.Done();

        // ---- 13: how to play guide (tabs) ----
        ScreenBuilder gd = new ScreenBuilder(ui, "GuideScreen", new Color(0.06f, 0.03f, 0.16f, 0.72f), body, bold, title);
        gd.Label("Title", "HOW TO PLAY", 84, title, new Vector2(0f, 452f), Gold, TextAnchor.MiddleCenter);
        string[] tabs = { "MODES", "SHOOTING", "IN GOAL", "DIFFICULTY", "KEEPERS", "CUPS & CAREER", "EXTRAS" };
        for (int i = 0; i < tabs.Length; i++)   // 0..6
            gd.Button("Tab" + i, tabs[i], new Vector2(-780f + i * 260f, 355f), new Vector2(245f, 66f), NavyBtn, 24, Gold);
        gd.Rect("Card", new Vector2(0f, -15f), new Vector2(1600f, 600f), new Color(0.05f, 0.03f, 0.14f, 0.9f), PanelSprite, true);
        hud.guideTitle = gd.Label("PageTitle", "", 50, title, new Vector2(0f, 240f), Cyan, TextAnchor.MiddleCenter);
        hud.guideBody = gd.Label("PageBody", "", 29, body, new Vector2(0f, -40f), Color.white, TextAnchor.UpperLeft);
        hud.guideBody.rectTransform.sizeDelta = new Vector2(1500f, 500f);
        hud.guideBody.rectTransform.anchoredPosition = new Vector2(0f, -40f);
        gd.home[gd.items.IndexOf(hud.guideBody.rectTransform)] = hud.guideBody.rectTransform.anchoredPosition;
        hud.guideBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        hud.guideBody.verticalOverflow = VerticalWrapMode.Truncate;
        hud.guideBody.lineSpacing = 1.1f;
        hud.guideBody.supportRichText = true;
        hud.guideBody.resizeTextForBestFit = true;
        hud.guideBody.resizeTextMinSize = 18;
        hud.guideBody.resizeTextMaxSize = 29;
        gd.Button("TutorialButton", "PLAY THE TUTORIAL", new Vector2(-230f, -395f), new Vector2(440f, 76f), NavyBtn, 30, Gold);   // 7
        gd.Button("BackButton", "BACK", new Vector2(230f, -395f), new Vector2(440f, 76f), GreenBtn, 34, Gold);                 // 8
        hud.screens[ScreenGuide] = gd.Done();

        // ---- bonus stamp (TOP BINS!) ----
        hud.bonusText = MakeText("Bonus", ui, title, "TOP BINS!", 140, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 150f), Gold);
        hud.bonusText.rectTransform.sizeDelta = new Vector2(1400f, 200f);
        hud.bonusText.gameObject.SetActive(false);

        // ---- confetti (above every screen) ----
        GameObject confRoot = new GameObject("Confetti");
        confRoot.transform.SetParent(ui, false);
        Stretch(confRoot.AddComponent<RectTransform>());
        hud.confetti = new RectTransform[60];
        hud.confettiImg = new Image[60];
        for (int i = 0; i < 60; i++)
        {
            Image c = MakeImage("Piece" + i, confRoot.transform, Color.white, null, false);
            Place(c.rectTransform, C, C, Vector2.zero, new Vector2(16f, 10f));
            c.gameObject.SetActive(false);
            hud.confetti[i] = c.rectTransform;
            hud.confettiImg[i] = c;
        }

        // ---- replay badge (top right) ----
        GameObject rb = new GameObject("ReplayBadge");
        rb.transform.SetParent(ui, false);
        RectTransform rbt = rb.AddComponent<RectTransform>();
        Place(rbt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -110f), new Vector2(260f, 70f));
        Image rbg = MakeImage("Back", rb.transform, new Color(0.03f, 0.05f, 0.1f, 0.8f), PanelSprite, true);
        Stretch(rbg.rectTransform);
        Image dot = MakeImage("Dot", rb.transform, new Color(1f, 0.2f, 0.2f), CircleSprite, false);
        Place(dot.rectTransform, new Vector2(0f, 0.5f), C, new Vector2(38f, 0f), new Vector2(24f, 24f));
        Text rtx = MakeText("Label", rb.transform, title, "REPLAY", 40, TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(66f, 0f), Color.white);
        rtx.rectTransform.sizeDelta = new Vector2(190f, 60f);
        rb.SetActive(false);
        hud.replayBadge = rb;

        // ---- commentary caption (top right, under the replay badge spot) ----
        GameObject cap = new GameObject("Commentary");
        cap.transform.SetParent(ui, false);
        RectTransform crt = cap.AddComponent<RectTransform>();
        Place(crt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40f, -24f), new Vector2(760f, 74f));
        hud.captionGroup = cap.AddComponent<CanvasGroup>();
        hud.captionGroup.alpha = 0f;
        hud.captionGroup.blocksRaycasts = false;
        Image cbg = MakeImage("Back", cap.transform, new Color(0.03f, 0.05f, 0.1f, 0.82f), PanelSprite, true);
        Stretch(cbg.rectTransform);
        Image cacc = MakeImage("Accent", cap.transform, Gold, null, false);
        Place(cacc.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(8f, 74f));
        Text ctag = MakeText("Tag", cap.transform, bold, "COMMENTARY", 16, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -6f), new Color(1f, 0.85f, 0.2f, 0.85f));
        ctag.rectTransform.sizeDelta = new Vector2(300f, 22f);
        hud.caption = MakeText("Line", cap.transform, title, "", 32, TextAnchor.MiddleLeft, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, -8f), Color.white);
        hud.caption.rectTransform.sizeDelta = new Vector2(720f, 52f);
        hud.caption.horizontalOverflow = HorizontalWrapMode.Wrap;
        hud.caption.verticalOverflow = VerticalWrapMode.Truncate;
        hud.caption.resizeTextForBestFit = true;
        hud.caption.resizeTextMinSize = 14;
        hud.caption.resizeTextMaxSize = 32;
        // ---- phone buttons (only shown on a touch screen) ----
        hud.touchButtons = new RectTransform[5];
        hud.touchImages = new Image[5];
        string[] tLabels = { "<", ">", "POWER", "II", "RUN" };
        Vector2[] tAnchor = { new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 0f) };
        Vector2[] tPos = { new Vector2(120f, 300f), new Vector2(300f, 300f), new Vector2(-170f, 300f), new Vector2(0f, -70f), new Vector2(-170f, 470f) };
        Vector2[] tSize = { new Vector2(150f, 150f), new Vector2(150f, 150f), new Vector2(240f, 150f), new Vector2(130f, 90f), new Vector2(240f, 110f) };
        for (int i = 0; i < 5; i++)
        {
            GameObject tb = new GameObject("Touch" + tLabels[i]);
            tb.transform.SetParent(ui, false);
            RectTransform trt = tb.AddComponent<RectTransform>();
            Place(trt, tAnchor[i], C, tPos[i], tSize[i]);
            Image tbg = MakeImage("Back", tb.transform, NavyBtn, ButtonSprite != null ? ButtonSprite : PanelSprite, true);
            Stretch(tbg.rectTransform);
            tbg.raycastTarget = false;
            Image tedge = MakeImage("Edge", tb.transform, new Color(Gold.r, Gold.g, Gold.b, 0.8f), null, false);
            Place(tedge.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(tSize[i].x - 24f, 5f));
            Text tl = MakeText("Label", tb.transform, i == 3 ? bold : title, tLabels[i], i < 2 ? 72 : (i == 4 ? 34 : 40), TextAnchor.MiddleCenter, C, C, Vector2.zero, Color.white);
            tl.rectTransform.sizeDelta = tSize[i];
            tl.raycastTarget = false;
            tb.SetActive(false);
            hud.touchButtons[i] = trt;
            hud.touchImages[i] = tbg;
        }

        // ---- gamepad cursor for the menus ----
        Image pc = MakeImage("PadCursor", ui, new Color(1f, 0.85f, 0.3f, 0.95f), CircleSprite, false);
        Place(pc.rectTransform, Vector2.zero, C, Vector2.zero, new Vector2(34f, 34f));
        pc.raycastTarget = false;
        Image pcDot = MakeImage("Dot", pc.transform, new Color(0.24f, 0.13f, 0.5f, 1f), CircleSprite, false);
        Place(pcDot.rectTransform, C, C, Vector2.zero, new Vector2(14f, 14f));
        pc.gameObject.SetActive(false);
        hud.padCursor = pc.rectTransform;

        // ---- tutorial card ----
        GameObject tut = new GameObject("TutorialCard");
        tut.transform.SetParent(ui, false);
        RectTransform tutRt = tut.AddComponent<RectTransform>();
        Place(tutRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(1180f, 150f));
        hud.tutorialGroup = tut.AddComponent<CanvasGroup>();
        hud.tutorialGroup.alpha = 0f;
        hud.tutorialGroup.blocksRaycasts = false;
        Image tutBg = MakeImage("Back", tut.transform, new Color(0.12f, 0.06f, 0.28f, 0.9f), PanelSprite, true);
        Stretch(tutBg.rectTransform);
        Image tutEdge = MakeImage("Accent", tut.transform, Gold, null, false);
        Place(tutEdge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(10f, 150f));
        hud.tutorialTag = MakeText("Tag", tut.transform, title, "", 40, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -12f), Gold);
        hud.tutorialTag.rectTransform.sizeDelta = new Vector2(1100f, 52f);
        hud.tutorialBody = MakeText("Body", tut.transform, bold, "", 34, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -66f), Color.white);
        hud.tutorialBody.rectTransform.sizeDelta = new Vector2(1110f, 80f);
        hud.tutorialBody.horizontalOverflow = HorizontalWrapMode.Wrap;
        hud.tutorialBody.resizeTextForBestFit = true;
        hud.tutorialBody.resizeTextMinSize = 18;
        hud.tutorialBody.resizeTextMaxSize = 34;
        tut.SetActive(false);

        // ---- achievement toast (top centre) ----
        GameObject toast = new GameObject("AchievementToast");
        toast.transform.SetParent(ui, false);
        RectTransform toastRt = toast.AddComponent<RectTransform>();
        Place(toastRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 140f), new Vector2(760f, 110f));
        Image toastBg = MakeImage("Back", toast.transform, new Color(0.12f, 0.06f, 0.28f, 0.95f), PanelSprite, true);
        Stretch(toastBg.rectTransform);
        Image toastEdge = MakeImage("Accent", toast.transform, Gold, null, false);
        Place(toastEdge.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(10f, 110f));
        if (TrophySprite != null)
        {
            Image cup = MakeImage("Cup", toast.transform, Color.white, TrophySprite, false);
            cup.preserveAspect = true;
            Place(cup.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(80f, 80f));
        }
        Text toastTag = MakeText("Tag", toast.transform, bold, "ACHIEVEMENT UNLOCKED", 22, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(122f, -14f), Cyan);
        toastTag.rectTransform.sizeDelta = new Vector2(600f, 30f);
        hud.achToastText = MakeText("Name", toast.transform, title, "", 44, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(122f, -42f), Gold);
        hud.achToastText.rectTransform.sizeDelta = new Vector2(620f, 60f);
        toast.SetActive(false);
        hud.achToast = toastRt;

        // ---- keeper card (right side, before the shootout) ----
        GameObject kc = new GameObject("KeeperCard");
        kc.transform.SetParent(ui, false);
        RectTransform kcRt = kc.AddComponent<RectTransform>();
        Place(kcRt, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(620f, 60f), new Vector2(560f, 200f));
        Image kcBg = MakeImage("Back", kc.transform, new Color(0.05f, 0.03f, 0.14f, 0.92f), PanelSprite, true);
        Stretch(kcBg.rectTransform);
        hud.keeperCardAccent = MakeImage("Accent", kc.transform, Cyan, null, false);
        Place(hud.keeperCardAccent.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(12f, 200f));
        Text kcTag = MakeText("Tag", kc.transform, bold, "IN GOAL", 22, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -14f), new Color(1f, 1f, 1f, 0.6f));
        kcTag.rectTransform.sizeDelta = new Vector2(500f, 30f);
        hud.keeperNick = MakeText("Nick", kc.transform, title, "", 52, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -40f), Cyan);
        hud.keeperNick.rectTransform.sizeDelta = new Vector2(510f, 66f);
        hud.keeperStyle = MakeText("Style", kc.transform, bold, "", 26, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -108f), Color.white);
        hud.keeperStyle.rectTransform.sizeDelta = new Vector2(510f, 34f);
        hud.keeperTip = MakeText("Tip", kc.transform, body, "", 22, TextAnchor.UpperLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(34f, -146f), new Color(1f, 1f, 1f, 0.75f));
        hud.keeperTip.rectTransform.sizeDelta = new Vector2(510f, 50f);
        hud.keeperTip.horizontalOverflow = HorizontalWrapMode.Wrap;
        kc.SetActive(false);
        hud.keeperCard = kcRt;

        // ---- performance overlay (F3 / pad Select / 3-finger tap) ----
        hud.perfText = MakeText("Perf", ui, body, "", 22, TextAnchor.LowerLeft, Vector2.zero, Vector2.zero, new Vector2(16f, 10f), new Color(0.6f, 1f, 0.6f));
        hud.perfText.rectTransform.sizeDelta = new Vector2(1200f, 30f);
        hud.perfText.gameObject.SetActive(false);

        // ---- run-up style (bottom right while you aim) ----
        hud.runUpText = MakeText("RunUp", ui, bold, "", 28, TextAnchor.LowerRight, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 40f), new Color(1f, 0.85f, 0.3f));
        hud.runUpText.rectTransform.sizeDelta = new Vector2(700f, 40f);
        hud.runUpText.gameObject.SetActive(false);

        // ---- "rotate your phone" (portrait on a phone) - on top of everything ----
        GameObject rot = new GameObject("RotateHint");
        rot.transform.SetParent(ui, false);
        Stretch(rot.AddComponent<RectTransform>());
        Image rotBg = MakeImage("Back", rot.transform, new Color(0.06f, 0.03f, 0.16f, 1f), null, false);
        Stretch(rotBg.rectTransform);
        Text rotT = MakeText("Label", rot.transform, title, "TURN YOUR PHONE\nSIDEWAYS", 90, TextAnchor.MiddleCenter, C, C, new Vector2(0f, 40f), Gold);
        rotT.rectTransform.sizeDelta = new Vector2(1600f, 400f);
        Text rotS = MakeText("Sub", rot.transform, bold, "TopBins plays in landscape", 40, TextAnchor.MiddleCenter, C, C, new Vector2(0f, -170f), Color.white);
        rotS.rectTransform.sizeDelta = new Vector2(1600f, 80f);
        rot.SetActive(false);
        hud.rotateHint = rot;
        pc.transform.SetAsLastSibling();
        return hud;
    }
}
