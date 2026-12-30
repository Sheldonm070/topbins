using System;
using System.Collections.Generic;
using UnityEngine;

// TopBins career: stats, unlockables, cups and the daily challenge. Everything is saved in PlayerPrefs,
// so it survives closing the game. PenaltyGame calls the Record... methods; the menus read from here.
public static class Progress
{
    // ------------------------------------------------------------------
    // STATS
    // ------------------------------------------------------------------
    public static readonly string[] StatKeys =
    {
        "Goals", "Shots", "TopBins", "Panenkas", "PowerGoals", "Saves", "KeeperFaced",
        "Matches", "Wins", "BestStreak", "Cup0", "Cup1", "Cup2", "DailyDone", "DailyBest", "FKBest", "KCBest"
    };
    public static readonly string[] StatNames =
    {
        "GOALS SCORED", "SHOTS TAKEN", "TOP BINS", "PANENKAS", "POWER SHOT GOALS", "SAVES MADE", "PENALTIES FACED",
        "MATCHES PLAYED", "MATCHES WON", "BEST SCORING STREAK", "SUDBURY CUPS", "ONTARIO CUPS", "WORLD CUPS",
        "DAILY CHALLENGES DONE", "BEST DAILY STREAK", "BEST FREE KICK SCORE (OF 5)", "BEST KEEPER CHALLENGE (OF 10)"
    };

    public static int Get(string key) { return PlayerPrefs.GetInt("TB.Stat." + key, 0); }
    public static void Set(string key, int v) { PlayerPrefs.SetInt("TB.Stat." + key, v); }
    public static void Add(string key, int v) { Set(key, Get(key) + v); }
    public static void Save() { PlayerPrefs.Save(); }

    static int streak;   // consecutive goals scored by you (this session, best is saved)

    public static void RecordShot(bool goal, bool topBins, bool panenka, bool power)
    {
        Add("Shots", 1);
        if (goal)
        {
            Add("Goals", 1);
            if (topBins) Add("TopBins", 1);
            if (panenka) Add("Panenkas", 1);
            if (power) Add("PowerGoals", 1);
            streak++;
            if (streak > Get("BestStreak")) Set("BestStreak", streak);
        }
        else streak = 0;
    }

    public static void RecordKeeper(bool saved)
    {
        Add("KeeperFaced", 1);
        if (saved) Add("Saves", 1);
    }

    public static void RecordMatch(bool won)
    {
        Add("Matches", 1);
        if (won) Add("Wins", 1);
        Save();
    }

    // ------------------------------------------------------------------
    // CUPS
    // ------------------------------------------------------------------
    public enum Keeper { Normal, EarlyDiver, StaysBig, ShotStopper, Gambler }
    public static readonly string[] KeeperStyleName = { "ALL-ROUNDER", "EARLY DIVER", "STAYS BIG", "SHOT STOPPER", "GAMBLER" };
    public static readonly string[] KeeperNick = { "THE ALL-ROUNDER", "QUICKSILVER", "THE WALL", "THE CAT", "THE GAMBLER" };
    public static readonly Color[] KeeperColor =
    {
        new Color(0.45f, 0.9f, 1f), new Color(1f, 0.85f, 0.25f), new Color(0.6f, 0.65f, 0.75f), new Color(0.4f, 1f, 0.5f), new Color(1f, 0.4f, 0.8f)
    };
    public static readonly string[] KeeperStyleTip =
    {
        "Reads some, guesses some.",
        "Commits before the ball is struck - chip it down the middle!",
        "Rarely dives far - aim for the corners.",
        "Reacts late but reads well - power beats him.",
        "Always picks a corner - the middle is often open."
    };

    public class Cup
    {
        public string name;
        public string[] opponents;
        public int[] level;          // 0 easy .. 4 legend
        public Keeper[] keepers;
        public Color trophyTint;
    }

    public static readonly Cup[] Cups =
    {
        new Cup { name = "SUDBURY CUP", opponents = new[] { "NICKEL CITY", "LAKEHEAD", "NORTH STARS" },
                  level = new[] { 0, 1, 2 }, keepers = new[] { Keeper.Gambler, Keeper.StaysBig, Keeper.EarlyDiver },
                  trophyTint = new Color(1f, 0.85f, 0.4f) },
        new Cup { name = "ONTARIO CUP", opponents = new[] { "LAKESHORE UTD", "CAPITAL CITY", "GREAT LAKES FC" },
                  level = new[] { 1, 2, 3 }, keepers = new[] { Keeper.ShotStopper, Keeper.Gambler, Keeper.StaysBig },
                  trophyTint = new Color(0.85f, 0.9f, 1f) },
        new Cup { name = "WORLD CUP", opponents = new[] { "SAMBA STARS", "IRON EAGLES", "LEGENDS XI" },
                  level = new[] { 2, 3, 4 }, keepers = new[] { Keeper.EarlyDiver, Keeper.ShotStopper, Keeper.Normal },
                  trophyTint = new Color(1f, 0.7f, 0.25f) },
    };

    public static bool CupUnlocked(int cup) { return cup == 0 || Get("Cup" + (cup - 1)) > 0; }
    public static void RecordCupWin(int cup) { Add("Cup" + cup, 1); Save(); }

    // ------------------------------------------------------------------
    // UNLOCKABLES
    // ------------------------------------------------------------------
    public enum Kind { Ball, Kit, Sky, Celebration }

    public class Item
    {
        public Kind kind;
        public int index;            // which ball / kit / sky group / celebration
        public string name;
        public string requirement;
        public Func<bool> unlocked;
    }

    public static readonly Item[] Items =
    {
        new Item { kind = Kind.Ball, index = 0, name = "CLASSIC BALL", requirement = "", unlocked = () => true },
        new Item { kind = Kind.Ball, index = 1, name = "GOLD BALL", requirement = "Win the Sudbury Cup", unlocked = () => Get("Cup0") > 0 },
        new Item { kind = Kind.Ball, index = 2, name = "NEON BALL", requirement = "Score 10 Top Bins", unlocked = () => Get("TopBins") >= 10 },
        new Item { kind = Kind.Ball, index = 3, name = "RETRO BALL", requirement = "Play 10 matches", unlocked = () => Get("Matches") >= 10 },
        new Item { kind = Kind.Kit, index = 0, name = "HOME KIT", requirement = "", unlocked = () => true },
        new Item { kind = Kind.Kit, index = 1, name = "PURPLE KIT", requirement = "Score 50 goals", unlocked = () => Get("Goals") >= 50 },
        new Item { kind = Kind.Kit, index = 2, name = "GREEN KIT", requirement = "Win the Ontario Cup", unlocked = () => Get("Cup1") > 0 },
        new Item { kind = Kind.Sky, index = 0, name = "EARTH SKIES", requirement = "", unlocked = () => true },
        new Item { kind = Kind.Sky, index = 1, name = "ALIEN SKIES", requirement = "Win the Ontario Cup", unlocked = () => Get("Cup1") > 0 },
        new Item { kind = Kind.Sky, index = 2, name = "SPACE SKIES", requirement = "Win the World Cup", unlocked = () => Get("Cup2") > 0 },
        new Item { kind = Kind.Celebration, index = 0, name = "CELEBRATION 1", requirement = "", unlocked = () => true },
        new Item { kind = Kind.Celebration, index = 1, name = "CELEBRATION 2", requirement = "Score 25 goals", unlocked = () => Get("Goals") >= 25 },
        new Item { kind = Kind.Celebration, index = 2, name = "CELEBRATION 3", requirement = "Score 5 Panenkas", unlocked = () => Get("Panenkas") >= 5 },
    };

    // the locked item you are closest to, e.g. "NEXT UNLOCK: NEON BALL  -  TOP BINS 3 / 10"
    static readonly string[] HintItem = { "NEON BALL", "RETRO BALL", "CELEBRATION 2", "PURPLE KIT", "CELEBRATION 3" };
    static readonly string[] HintKey = { "TopBins", "Matches", "Goals", "Goals", "Panenkas" };
    static readonly string[] HintWhat = { "TOP BINS", "MATCHES", "GOALS", "GOALS", "PANENKAS" };
    static readonly int[] HintTarget = { 10, 10, 25, 50, 5 };

    public static string NextUnlockHint()
    {
        float best = -1f;
        string line = "";
        for (int i = 0; i < HintItem.Length; i++)
        {
            int have = Get(HintKey[i]);
            if (have >= HintTarget[i]) continue;
            float f = have / (float)HintTarget[i];
            if (f > best) { best = f; line = "NEXT UNLOCK: " + HintItem[i] + "  -  " + HintWhat[i] + " " + have + " / " + HintTarget[i]; }
        }
        if (line == "" && Get("Cup0") == 0) line = "NEXT UNLOCK: GOLD BALL  -  WIN THE SUDBURY CUP";
        return line;
    }

    // equipped ball / kit (skies and celebrations are used automatically once unlocked)
    public static int Equipped(Kind k) { return PlayerPrefs.GetInt("TB.Equip." + k, 0); }
    public static void Equip(Kind k, int index) { PlayerPrefs.SetInt("TB.Equip." + k, index); Save(); }

    public static bool IsUnlocked(Kind k, int index)
    {
        foreach (Item it in Items) if (it.kind == k && it.index == index) return it.unlocked();
        return false;
    }

    // items unlocked since the last time the player was told about them
    public static List<Item> NewUnlocks()
    {
        List<Item> list = new List<Item>();
        foreach (Item it in Items)
        {
            string key = "TB.Seen." + it.kind + it.index;
            if (it.unlocked() && PlayerPrefs.GetInt(key, 0) == 0)
            {
                PlayerPrefs.SetInt(key, 1);
                if (it.requirement != "") list.Add(it);
            }
        }
        return list;
    }

    // ------------------------------------------------------------------
    // DAILY CHALLENGE
    // ------------------------------------------------------------------
    public enum Goal { TopBins, CleanSheetWin, Saves, Panenka, WinHard, PowerGoals }

    public class Daily
    {
        public Goal goal;
        public int target;
        public int difficulty;
        public int shots;
        public string text;
    }

    static int DayNumber(DateTime d) { return (int)(d.Date - new DateTime(2024, 1, 1)).TotalDays; }

    public static Daily Today()
    {
        int day = DayNumber(DateTime.Now);
        System.Random r = new System.Random(day * 7919);
        Daily d = new Daily();
        d.goal = (Goal)(r.Next(6));
        d.difficulty = 1 + r.Next(2);           // normal or hard
        d.shots = 5;
        switch (d.goal)
        {
            case Goal.TopBins: d.target = 2 + r.Next(2); d.text = "SCORE " + d.target + " TOP BINS IN ONE MATCH"; break;
            case Goal.CleanSheetWin: d.target = 1; d.text = "WIN WITHOUT MISSING A PENALTY"; break;
            case Goal.Saves: d.target = 2; d.text = "SAVE 2 PENALTIES IN ONE MATCH"; break;
            case Goal.Panenka: d.target = 1; d.text = "SCORE A PANENKA AND WIN"; break;
            case Goal.WinHard: d.target = 1; d.difficulty = 2; d.text = "WIN A SHOOTOUT ON HARD"; break;
            default: d.target = 2; d.text = "SCORE 2 POWER SHOTS IN ONE MATCH"; break;
        }
        d.text += "  (" + (d.difficulty == 2 ? "HARD" : "NORMAL") + ")";
        return d;
    }

    public static bool DoneToday() { return PlayerPrefs.GetInt("TB.DailyDay", -1) == DayNumber(DateTime.Now); }

    public static int DailyStreak()
    {
        int last = PlayerPrefs.GetInt("TB.DailyDay", -99);
        int today = DayNumber(DateTime.Now);
        if (last < today - 1) return 0;   // missed a day
        return PlayerPrefs.GetInt("TB.DailyStreak", 0);
    }

    // returns the new streak
    public static int CompleteDaily()
    {
        int today = DayNumber(DateTime.Now);
        int last = PlayerPrefs.GetInt("TB.DailyDay", -99);
        if (last == today) return PlayerPrefs.GetInt("TB.DailyStreak", 1);
        int s = (last == today - 1) ? PlayerPrefs.GetInt("TB.DailyStreak", 0) + 1 : 1;
        PlayerPrefs.SetInt("TB.DailyDay", today);
        PlayerPrefs.SetInt("TB.DailyStreak", s);
        Add("DailyDone", 1);
        if (s > Get("DailyBest")) Set("DailyBest", s);
        Save();
        return s;
    }

    // per-match counters for the daily challenge
    public static int matchTopBins, matchSaves, matchPanenkas, matchPowerGoals, matchMisses;
    public static void ResetMatch() { matchTopBins = matchSaves = matchPanenkas = matchPowerGoals = matchMisses = 0; }

    public static bool DailyMet(Daily d, bool won)
    {
        switch (d.goal)
        {
            case Goal.TopBins: return matchTopBins >= d.target;
            case Goal.CleanSheetWin: return won && matchMisses == 0;
            case Goal.Saves: return matchSaves >= d.target;
            case Goal.Panenka: return won && matchPanenkas >= 1;
            case Goal.WinHard: return won;
            default: return matchPowerGoals >= d.target;
        }
    }

    // ------------------------------------------------------------------
    // CAREER: start at a Sudbury club, 3-match seasons, transfer offers to bigger clubs
    // ------------------------------------------------------------------
    public class Club
    {
        public string name;
        public int level;            // CPU difficulty 0 easy .. 4 legend
        public int kit;              // 0 home, 1 purple, 2 green
        public Color color;
        public string[] opponents;
    }

    public static readonly Club[] Clubs =
    {
        new Club { name = "SUDBURY ROVERS", level = 0, kit = 0, color = new Color(1f, 0.45f, 0.42f),
                   opponents = new[] { "COPPER CLIFF", "LIVELY UNITED", "VALLEY EAST", "CAPREOL CITY" } },
        new Club { name = "NORTH BAY ATHLETIC", level = 1, kit = 1, color = new Color(0.75f, 0.5f, 1f),
                   opponents = new[] { "TIMMINS TOWN", "SAULT CITY", "PARRY SOUND", "ELLIOT LAKE" } },
        new Club { name = "OTTAWA CAPITALS", level = 2, kit = 2, color = new Color(0.4f, 0.95f, 0.55f),
                   opponents = new[] { "KINGSTON PORT", "BARRIE BAY", "PETERBOROUGH", "GUELPH CITY" } },
        new Club { name = "TORONTO HARBOUR FC", level = 3, kit = 0, color = new Color(0.45f, 0.75f, 1f),
                   opponents = new[] { "MONTREAL ROYALE", "VANCOUVER TIDE", "CALGARY PEAKS", "HALIFAX ANCHORS" } },
        new Club { name = "EURO GIANTS", level = 4, kit = 1, color = new Color(1f, 0.8f, 0.25f),
                   opponents = new[] { "REAL CORONA", "INTER STELLA", "ATLETICO NORTE", "DYNAMO RIGA" } },
    };

    public const int SeasonMatches = 3;

    public static bool CareerStarted() { return PlayerPrefs.GetInt("TB.Car.Started", 0) == 1; }
    public static int CareerClub() { return Mathf.Clamp(PlayerPrefs.GetInt("TB.Car.Club", 0), 0, Clubs.Length - 1); }
    public static int CareerSeason() { return PlayerPrefs.GetInt("TB.Car.Season", 1); }
    public static int CareerMatch() { return PlayerPrefs.GetInt("TB.Car.Match", 0); }
    public static int CareerWins() { return PlayerPrefs.GetInt("TB.Car.Wins", 0); }
    public static int CareerOffer() { return PlayerPrefs.GetInt("TB.Car.Offer", -1); }
    public static int CareerTitles() { return PlayerPrefs.GetInt("TB.Car.Titles", 0); }
    public static Club CurrentClub() { return Clubs[CareerClub()]; }

    public static void NewCareer()
    {
        PlayerPrefs.SetInt("TB.Car.Started", 1);
        PlayerPrefs.SetInt("TB.Car.Club", 0);
        PlayerPrefs.SetInt("TB.Car.Season", 1);
        PlayerPrefs.SetInt("TB.Car.Match", 0);
        PlayerPrefs.SetInt("TB.Car.Wins", 0);
        PlayerPrefs.SetInt("TB.Car.Offer", -1);
        PlayerPrefs.SetInt("TB.Car.Titles", 0);
        Save();
    }

    // this season's fixtures go round the club's league in a different order every season
    public static string CareerOpponent()
    {
        Club c = CurrentClub();
        int i = (CareerMatch() + CareerSeason() * 3) % c.opponents.Length;
        return c.opponents[i];
    }

    public static Keeper CareerKeeper()
    {
        string o = CareerOpponent();
        int h = 0;
        foreach (char ch in o) h = h * 31 + ch;
        return (Keeper)(Mathf.Abs(h) % 5);
    }

    // returns a line for the end screen
    public static string RecordCareerMatch(bool won)
    {
        int m = CareerMatch() + 1, w = CareerWins() + (won ? 1 : 0);
        PlayerPrefs.SetInt("TB.Car.Started", 1);
        if (m < SeasonMatches)
        {
            PlayerPrefs.SetInt("TB.Car.Match", m);
            PlayerPrefs.SetInt("TB.Car.Wins", w);
            Save();
            return "SEASON " + CareerSeason() + ":  " + w + " WIN" + (w == 1 ? "" : "S") + " FROM " + m + "  -  NEXT: " + CareerOpponent();
        }
        // season over
        int club = CareerClub();
        string line = "SEASON " + CareerSeason() + " OVER:  " + w + " / " + SeasonMatches + " WINS.  ";
        if (w == SeasonMatches) { PlayerPrefs.SetInt("TB.Car.Titles", CareerTitles() + 1); line += "PERFECT SEASON - LEAGUE CHAMPIONS!  "; }
        if (w >= 2 && club < Clubs.Length - 1)
        {
            PlayerPrefs.SetInt("TB.Car.Offer", club + 1);
            line += "TRANSFER OFFER FROM " + Clubs[club + 1].name + "!";
        }
        else if (w >= 2) line += "YOU ARE A LEGEND OF THE GAME!";
        else line += "THE BOARD WANTS MORE NEXT SEASON.";
        PlayerPrefs.SetInt("TB.Car.Season", CareerSeason() + 1);
        PlayerPrefs.SetInt("TB.Car.Match", 0);
        PlayerPrefs.SetInt("TB.Car.Wins", 0);
        Save();
        return line;
    }

    public static void AnswerOffer(bool accept)
    {
        int o = CareerOffer();
        if (accept && o >= 0) PlayerPrefs.SetInt("TB.Car.Club", o);
        PlayerPrefs.SetInt("TB.Car.Offer", -1);
        Save();
    }

    // ------------------------------------------------------------------
    // ACHIEVEMENTS
    // ------------------------------------------------------------------
    public static readonly string[] AchId =
    {
        "FirstGoal", "TopBins", "Panenka", "Rocket", "Maestro", "Save", "SuddenSave", "SuddenGoal",
        "Perfect", "CleanSheet", "MindGames", "Sudbury", "World", "Transfer", "Euro", "Dedicated"
    };
    public static readonly string[] AchName =
    {
        "OFF THE MARK", "TOP BINS", "COOL AS YOU LIKE", "ROCKET MAN", "THE MAESTRO", "SAFE HANDS", "SUDDEN DEATH HERO", "NERVES OF STEEL",
        "PERFECT FIVE", "BRICK WALL", "HEAD GAMES", "LOCAL HERO", "WORLD CHAMPION", "ON THE MOVE", "TOP OF THE LADDER", "DEDICATED"
    };
    public static readonly string[] AchDesc =
    {
        "Score your first goal", "Score in the top corner", "Score a Panenka", "Score with a power shot",
        "3 Panenkas in one match", "Save a penalty", "Save a penalty in sudden death", "Score in sudden death",
        "Win scoring 5 or more without a miss", "Win without conceding", "Make the CPU miss with mind games", "Win the Sudbury Cup",
        "Win the World Cup", "Earn your first transfer", "Sign for Euro Giants", "Reach a 3-day daily streak"
    };

    public static bool HasAch(int i) { return PlayerPrefs.GetInt("TB.Ach." + AchId[i], 0) == 1; }
    public static int AchCount() { int n = 0; for (int i = 0; i < AchId.Length; i++) if (HasAch(i)) n++; return n; }

    // true if it was new
    public static bool Unlock(string id)
    {
        int i = System.Array.IndexOf(AchId, id);
        if (i < 0 || HasAch(i)) return false;
        PlayerPrefs.SetInt("TB.Ach." + id, 1);
        Save();
        return true;
    }
}
