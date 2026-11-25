using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace RailTracer
{
    // The save file: one slot, overwritten automatically, plus progress and settings.
    [System.Serializable]
    public class SaveData
    {
        public RunSave run;                                  // null: nothing to continue
        public bool hasRun;                                  // JsonUtility never writes null, so this says whether `run` is real
        public bool played;                                  // boarded at least once: Journey and Endless show on the start screen
        public bool[] cleared = new bool[Train.Cars];        // Journey cars (all three trains) cleared at least once
        public BestTicket[] best = new BestTicket[Train.Cars];
        public int[] fewestTurns = new int[Train.Cars];       // Journey cars: the fewest turns any clear took (0 = none; 20.9, older saves take their best ticket's)
        public Settings settings = new Settings();
        public List<string> tutorial = new List<string>();   // the tutorial cards had or skipped (Tutorial)
        public int endlessCleared;                           // endless cars cleared, ever (ENDLESS_10); old saves read 0
    }

    // The run in progress, as of the start of the current player turn: which car, its seed and the health you came
    // in with, and every command since (Carriage.Do), replayed onto a fresh car to restore it exactly.
    [System.Serializable]
    public class RunSave
    {
        public bool endless, walk;  // walk: in the walk-through car before car `car`
        public int car;             // Journey: 0-14 (train 1 is 0-4); endless: car number from 1
        public int carSeed;         // endless: the layout's seed
        public int seed, startHp, turn;
        public List<string> history = new List<string>();
    }

    // Best result per demo car: most killed plus broken, then fewest turns.
    [System.Serializable]
    public class BestTicket
    {
        public bool set;
        public int killed, broken, turns;
        public bool Beats(BestTicket o) => o == null || !o.set || killed + broken > o.killed + o.broken || (killed + broken == o.killed + o.broken && turns < o.turns);
    }

    [System.Serializable]
    public class Settings
    {
        public bool killCam = true;
        public float killCamSlowMo = 0.25f; // on by default, at a quarter speed
        public float killCamChance = 0.75f; // how often a kill gets the kill cam (0-1), when it's on
        public int enemySpeed = 1;       // the enemy turn: 0 slow, 1 normal, 2 fast
        public float masterVolume = 1f;  // everything (AudioListener.volume), 0-1
        public float musicVolume = 1f;   // the music on top of that, 0-1
        public float sfxVolume = 1f;     // the sound effects on top of master, 0-1 (20.1; older saves read 1)
        public int windowMode = -1; // FullScreenMode (FullScreenWindow or Windowed; an old ExclusiveFullScreen reads as FullScreenWindow), -1 = as the player started
        public int width, height;   // the windowed size; 0 = as the player started
    }

    // The train and its menus: the demo's five cars in order (Train), legend and cooldowns reset each car and half
    // your health back, the walk-through car between cars, Endless mode, saves, and the start / Journey / Options
    // screens over the real carriages.
    public partial class Game
    {
        enum Phase { Menu, Entering, Play }
        enum MenuScreen { Start, Journey, Options, Controls, ResetData }
        Phase phase = Phase.Menu;
        MenuScreen screen = MenuScreen.Start;
        CarDef car = Train.Demo(0);
        bool endless, walking;
        int carIndex;          // Journey: 0-14 across the three trains; endless: car number from 1 (in the walk-through car: the car ahead)
        int carSeed;           // endless: the car's layout
        int rulesSeed = 1, startHp = 30;
        List<string> replay;   // a save's commands, replayed by the next Build
        SaveData save = new SaveData();
        string choice;         // the centre panel: null, "pause" or "board" (the next car)
        float winHeld = -1f;   // holding Space on the win card
        public float standUpTime = 0.4f; // clearing a car crouched: the beat to stand before walking out
        bool boardAsked;       // the board popup has shown for this visit to the glowing tile
        GameObject glow;
        int journeyPick = -1;
        public float tableLampHeight = 1.01f; // a dining table lamp's bulb, above the floor
        public float journeyZoom = 55f; // Journey: how far the camera stands from the picked car

        // The demo build (SteamBuild.BuildDemo sets DEMO): car 1 only, then the thanks card; its own save file.
#if DEMO
        const bool Demo = true;
#else
        const bool Demo = false;
#endif
        static string SavePath => Path.Combine(Application.persistentDataPath, Demo ? "demo_save.json" : "save.json");
        static readonly float[] SlowMos = { 1f, 0.75f, 0.5f, 0.25f };
        static readonly float[] Chances = { 1f, 0.75f, 0.5f, 0.25f };
        static readonly string[] EnemySpeeds = { "Slow", "Normal", "Fast" };
        static readonly float[] EnemyPaces = { 0.6f, 1f, 1.8f };
        // How fast the enemy turn plays (Options): the pauses between enemies shorter, their walks quicker.
        float EnemyPace => EnemyPaces[Mathf.Clamp(save.settings.enemySpeed, 0, EnemyPaces.Length - 1)];
        bool KillCamOn => save.settings.killCam;
        // The kill that clears the car always gets the kill cam (20.3), even with it switched off; other kills roll for it.
        bool RollKillCam() => c.Won || (KillCamOn && Random.value < save.settings.killCamChance);
        public const int MaxHpCarry = 30;

        // ---- Saves ----

        void LoadSave()
        {
            try { if (File.Exists(SavePath)) save = JsonUtility.FromJson<SaveData>(File.ReadAllText(SavePath)) ?? new SaveData(); }
            catch (System.Exception ex) { Debug.LogWarning("Rail Tracer: couldn't read the save (" + ex.Message + "); starting fresh."); save = new SaveData(); }
            // Saves from before trains 2 and 3 have 5 entries: grown to 15, train 1's progress kept.
            System.Array.Resize(ref save.cleared, Train.Cars);
            System.Array.Resize(ref save.best, Train.Cars);
            for (int i = 0; i < save.best.Length; i++) save.best[i] ??= new BestTicket();
            System.Array.Resize(ref save.fewestTurns, Train.Cars);
            for (int i = 0; i < Train.Cars; i++) if (save.fewestTurns[i] == 0 && save.best[i].set) save.fewestTurns[i] = save.best[i].turns; // before 20.9
            save.settings ??= new Settings();
            save.tutorial ??= new List<string>();
            Tutorial.Use(save.tutorial, WriteSave);
            if (!save.hasRun) save.run = null;
            if (save.run != null && (save.run.history == null || (!save.run.endless && (save.run.car < 0 || save.run.car >= Train.Cars)))) save.run = null;
        }

        void WriteSave()
        {
            save.hasRun = save.run != null;
            // To a temp file, then swapped in: a crash mid-write leaves the old save, not a torn one (that Steam Cloud would sync).
            try
            {
                string tmp = SavePath + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(save));
                if (File.Exists(SavePath)) File.Replace(tmp, SavePath, null); else File.Move(tmp, SavePath);
            }
            catch (System.Exception ex) { Debug.LogWarning("Rail Tracer: couldn't write the save: " + ex.Message); }
        }

        // The run as of now (called at the start of each player turn, and when a car or walk-through begins).
        void AutoSave()
        {
            save.run = new RunSave
            {
                endless = endless, walk = walking, car = carIndex, carSeed = carSeed, seed = rulesSeed, startHp = startHp,
                turn = c.Round, history = walking ? new List<string>() : c.history.ToList(),
            };
            WriteSave();
        }

        // Fullscreen is always a borderless window at the desktop's own resolution, never exclusive: exclusive mode switches
        // the monitor's display mode, so alt-tab resized every other window and Print Screen broke. The Resolution
        // setting is the windowed size.
        static bool Windowed(Settings s) => s.windowMode >= 0 ? s.windowMode == (int)FullScreenMode.Windowed : Screen.fullScreenMode == FullScreenMode.Windowed;

        void ApplySettings()
        {
            var s = save.settings;
            killCamSlowMo = s.killCamSlowMo;
            AudioListener.volume = s.masterVolume;
            if (s.windowMode == (int)FullScreenMode.ExclusiveFullScreen || s.windowMode == (int)FullScreenMode.MaximizedWindow) s.windowMode = (int)FullScreenMode.FullScreenWindow;
            if (Windowed(s))
            {
                if (s.width > 0 && s.height > 0) Screen.SetResolution(s.width, s.height, FullScreenMode.Windowed);
                else Screen.fullScreenMode = FullScreenMode.Windowed;
            }
            else if (s.windowMode >= 0 || Screen.fullScreenMode != FullScreenMode.FullScreenWindow)
                Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
        }

        // ---- Cars ----

        CarDef CurrentDef() => walking ? Train.WalkThrough() : endless ? Train.Endless(carIndex, carSeed) : Train.Demo(carIndex);

        string CarLabel() => walking ? "Between cars" : endless ? $"Endless · car {carIndex}" : $"{Train.TrainNames[Train.TrainOf(carIndex)]} · car {carIndex % Train.TrainCars + 1} of {Train.TrainCars}";

        // The walk-through car's card: after a train's last car, the next train named.
        void WalkCard()
        {
            bool newTrain = !endless && carIndex % Train.TrainCars == 0 && carIndex < Train.Cars;
            hud.ShowCard("Between cars", "A quiet carriage.", newTrain ? $"Next: {Train.TrainNames[Train.TrainOf(carIndex)]}." : "Walk on to the far door.", null, 2.5f, true);
        }

        // A car from scratch: legend 0, cooldowns clear, lamps warm, `hp` health.
        void StartCar(bool endlessRun, int index, int hp, bool newLayout = true)
        {
            endless = endlessRun;
            walking = false;
            cardThen = null;
            carIndex = index;
            if (endless && newLayout) carSeed = Random.Range(1, int.MaxValue);
            car = CurrentDef();
            rulesSeed = seed != 0 ? seed : Random.Range(1, int.MaxValue);
            startHp = Mathf.Clamp(hp, 1, MaxHpCarry);
            replay = null;
            StopAllCoroutines();
            hopShots.Clear();
            if (hud != null) hud.shownHp = -1;
            save.played = true;
            Build();
            AutoSave();
        }

        // R: the current car again from its start (the health you came in with).
        void RestartCar()
        {
            if (!walking) StartCar(endless, carIndex, startHp, newLayout: false); // an endless car keeps its layout
        }

        // The run in the save, rebuilt exactly as of the start of its turn.
        void ResumeSave()
        {
            var r = save.run;
            endless = r.endless;
            walking = r.walk;
            carIndex = r.car;
            carSeed = r.carSeed;
            car = CurrentDef();
            rulesSeed = r.seed;
            startHp = r.startHp;
            replay = r.history;
            Build();
        }

        // Car 1 with nobody in it: the start screen's backdrop when there's no save.
        void BuildEmptyBackdrop()
        {
            endless = walking = false;
            carIndex = 0;
            var first = Train.Demo(0);
            car = new CarDef { name = first.name, blurb = first.blurb, kind = first.kind, map = first.map, spawns = new int[0][], patrols = new Dictionary<int, Cell[]>() };
            rulesSeed = 1;
            startHp = MaxHpCarry;
            Build();
        }

        bool BackdropIsEmpty => save.run == null;

        // Options > Reset data, confirmed: a fresh save (no run, nothing cleared, no best tickets, default settings), the
        // tutorial tips forgotten, and the start screen over an empty car 1 again.
        void ResetData()
        {
            save = new SaveData();
            Tutorial.Use(save.tutorial, WriteSave);
            WriteSave();
            ApplySettings();
            BuildEmptyBackdrop();
            BuildMenuTrain();
        }

        // The win card is up: record the ticket, mark the car cleared.
        void RecordClear()
        {
            if (walking) return;
            if (endless) { save.endlessCleared++; WriteSave(); return; }
            var t = new BestTicket
            {
                set = true, killed = c.enemies.Count(e => e.state == EnemyState.Dead),
                broken = c.enemies.Count(e => e.state == EnemyState.Broken || e.state == EnemyState.Fled), turns = c.Round,
            };
            save.cleared[carIndex] = true;
            if (t.Beats(save.best[carIndex])) save.best[carIndex] = t;
            if (save.fewestTurns[carIndex] == 0 || c.Round < save.fewestTurns[carIndex]) save.fewestTurns[carIndex] = c.Round;
            WriteSave();
        }

        // A Journey car cleared within its target turns, ever (the Journey screen's stamp; the _TARGET achievements).
        bool InTarget(int g) => save.fewestTurns[g] > 0 && save.fewestTurns[g] <= Train.Demo(g).targetTurns;
        bool TrainInTarget(int train) => Enumerable.Range(train * Train.TrainCars, Train.TrainCars).All(InTarget);

        // The win card is up: the Steam achievements this clear earns (a Journey or endless car).
        void AchievementsForClear()
        {
            if (walking) return;
            if (c.hitsTaken == 0) Achievements.Unlock(Achievements.Untouched); // no hit at all: health or a shield's legend
            if (!c.enemies.Exists(e => e.hasSeen)) Achievements.Unlock(Achievements.Unseen);
            if (endless) { if (save.endlessCleared >= 10) Achievements.Unlock(Achievements.Endless10); return; } // lifetime (RecordClear)
            if (carIndex % Train.TrainCars == Train.TrainCars - 1)
                Achievements.Unlock(new[] { Achievements.Train1, Achievements.Train2, Achievements.Train3 }[Train.TrainOf(carIndex)]);
            // Every car of a train within its target, in any order, over any runs (after RecordClear: this clear counts).
            int train = Train.TrainOf(carIndex);
            if (TrainInTarget(train)) Achievements.Unlock(new[] { Achievements.Train1Target, Achievements.Train2Target, Achievements.Train3Target }[train]);
            if (Enumerable.Range(0, Train.Trains).All(TrainInTarget)) Achievements.Unlock(Achievements.AllTarget);
        }

        static string Ticket(BestTicket b) => b == null || !b.set ? "No ticket yet" : $"{b.killed} killed, {b.broken} broken, {b.turns} turns";

        // Off the cleared car: walk out of the far door, then the walk-through car, or on a train's last car the
        // train-complete card.
        IEnumerator ExitCar()
        {
            busy = true;
            bool trainEnd = TrainEnd;
            // Triumphant: on your feet first, then out of the far door at the normal pace (a confident walk clip later).
            if (c.crouched)
            {
                c.crouched = false; // the car is won, so the rules take no more moves: just stand
                for (float time = 0f; time < standUpTime; time += Time.deltaTime) yield return null;
            }
            var door = new Cell(c.W - 1, c.H / 2);
            var path = PathOut(c.player, door);
            hopRunning = exiting = true; // the view walks you, not the rules
            var points = path.Select(World).ToList();
            points.Add(World(door) + Vector3.right * 1.6f); // through the door
            foreach (var p in points)
            {
                while ((playerShown - p).sqrMagnitude > 1e-4f)
                {
                    var before = playerShown;
                    playerShown = Vector3.MoveTowards(playerShown, p, WalkOutSpeed * Time.deltaTime);
                    hopMoving = true;
                    var step = playerShown - before;
                    if (step.sqrMagnitude > 1e-6f) playerFacing = step.normalized;
                    if (c.legend >= footprintsFrom) Footprints(step); // the hop flag above would keep Sync from laying them
                    StepAside(path);
                    camTarget = playerShown;
                    yield return null;
                }
            }
            hopMoving = false;
            busy = false;
            // Out of a train's last car you stay out there (still "walking out", so the view doesn't walk you back to
            // the rules' tile) until the menu rebuilds the scene.
            if (trainEnd) { StartCoroutine(TrainCompleteCard()); yield break; }
            hopRunning = exiting = false;
            int hp = c.hp;
            walking = true;
            carIndex++;
            car = Train.WalkThrough();
            rulesSeed = Random.Range(1, int.MaxValue);
            startHp = hp;
            Build();
            AutoSave();
        }

        // A train's last car (Journey): you walk out as from any car, then the "<train> complete" card; any key or click
        // goes back to the menu, on Journey with the next train's car 1 picked (after train 3: the thank-you card first,
        // then Journey on its last car). The finished run leaves the save: nothing to continue.
        bool TrainEnd => !endless && !walking && (Demo || carIndex % Train.TrainCars == Train.TrainCars - 1);

        void WalkOn()
        {
            hud.HideCard();
            StartCoroutine(ExitCar());
        }

        void JourneyAt(int g)
        {
            OpenMenu();
            screen = MenuScreen.Journey;
            ShowTrain(Train.TrainOf(g));
            journeyPick = g % Train.TrainCars;
        }

        // Out of a train's last car: the run is over, and after a moment the train-complete card.
        public float thanksDelay = 1.2f; // before the train-complete card
        IEnumerator TrainCompleteCard()
        {
            save.run = null;
            WriteSave();
            for (float time = 0f; time < thanksDelay; time += Time.deltaTime) yield return null;
            int g = carIndex;
            if (Demo)
            {
                EndCard("Thanks for playing the demo",
                    "If you enjoyed it, get the full game on Steam: three trains, fifteen cars and Endless mode.",
                    OpenMenu);
                yield break;
            }
            EndCard($"{Train.TrainNames[Train.TrainOf(g)]} complete",
                "The inspector has collected every ticket on this train.",
                () =>
                {
                    if (g == Train.Cars - 1)
                        EndCard("Thanks for playing",
                            "Thanks for playing the demo! If you enjoyed it, please leave a review and join our Discord.\n\nTry the Endless mode for more fun!",
                            () => JourneyAt(Train.Cars - 1));
                    else JourneyAt(g + 1);
                });
        }

        // A card like the tutorial's over the car (not a tutorial card: shown even if the tutorial was skipped); any key
        // or click runs `then`.
        System.Action cardThen;
        void EndCard(string title, string body, System.Action then)
        {
            hud.ShowTutorial(title, null, body, Pad.Active ? "Press any button" : "Click or press any key", skippable: false);
            hud.SetTutorialTargets(new List<Rect>());
            cardThen = then;
        }

        // True while an end card is up (it takes the input).
        bool EndCardStep(Keyboard kb, Pointer mouse)
        {
            if (cardThen == null) return false;
            bool any = (kb != null && kb.anyKey.wasPressedThisFrame) || Pad.AnyDown || (mouse != null && (mouse.click || mouse.rclick));
            if (any)
            {
                var then = cardThen;
                cardThen = null;
                hud.HideTutorial();
                then();
            }
            return true;
        }

        static bool Begging(Enemy e) => e.state == EnemyState.Broken && !e.fleeing;

        // On the walk out, anyone still begging on your way shuffles to the side as you reach them (within Step Aside At,
        // metres), onto a free tile beside theirs off your path (across the car first); you walk on straight (20.5).
        public float stepAsideAt = 1.4f;
        void StepAside(List<Cell> path)
        {
            foreach (var e in c.enemies)
            {
                if (!Begging(e) || asideAt.ContainsKey(e) || !path.Contains(e.pos)) continue;
                if ((World(e.pos) - playerShown).sqrMagnitude > stepAsideAt * stepAsideAt) continue;
                var taken = new HashSet<Cell>(c.enemies.Where(o => o != e && o.state == EnemyState.Broken).Select(o => o.pos));
                foreach (var kv in asideAt) taken.Add(new Cell(Mathf.RoundToInt(kv.Value.x), Mathf.RoundToInt(-kv.Value.z)));
                var side = new[] { new Cell(0, 1), new Cell(0, -1), new Cell(1, 0), new Cell(-1, 0), new Cell(1, 1), new Cell(1, -1), new Cell(-1, 1), new Cell(-1, -1) }
                    .Select(d => new Cell(e.pos.x + d.x, e.pos.y + d.y))
                    .Where(n => c.InBounds(n) && !c.Blocked(n) && !path.Contains(n) && !taken.Contains(n) && c.bodies.All(b => b.pos != n))
                    .Cast<Cell?>().FirstOrDefault();
                if (side.HasValue) asideAt[e] = World(side.Value);
            }
        }

        // The shortest walk from `a` to `b` round seats, luggage and anyone still standing (bodies are stepped over).
        List<Cell> PathOut(Cell a, Cell b)
        {
            var parent = new Dictionary<Cell, Cell>();
            var q = new Queue<Cell>();
            q.Enqueue(a);
            parent[a] = a;
            while (q.Count > 0)
            {
                var at = q.Dequeue();
                if (at == b) break;
                foreach (var d in new[] { new Cell(1, 0), new Cell(-1, 0), new Cell(0, 1), new Cell(0, -1) })
                {
                    var n = new Cell(at.x + d.x, at.y + d.y);
                    // The begging don't block the way: they shuffle aside as you reach them (StepAside, 20.5).
                    if (!c.InBounds(n) || c.Blocked(n) || parent.ContainsKey(n) || (c.EnemyAt(n) is Enemy o && !Begging(o) && n != b)) continue;
                    parent[n] = at;
                    q.Enqueue(n);
                }
            }
            var path = new List<Cell>();
            if (!parent.ContainsKey(b)) return path;
            for (var at = b; at != a; at = parent[at]) path.Add(at);
            path.Reverse();
            return path;
        }

        // The walk-through car: the glowing tile by the far door asks to board the next car.
        Cell GlowTile => new Cell(c.W - 1, c.H / 2);

        void BuildGlow()
        {
            if (!walking) return;
            glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(glow.GetComponent<Collider>());
            glow.name = "Board Tile";
            glow.transform.SetParent(root, false);
            glow.transform.localPosition = World(GlowTile) + Vector3.up * 0.035f;
            glow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            glow.transform.localScale = Vector3.one * 0.9f;
            glow.GetComponent<Renderer>().sharedMaterial = Transparent(Fill(Bone, 0.5f));
            var light = new GameObject("Board Light").AddComponent<Light>();
            light.transform.SetParent(glow.transform, false);
            light.transform.localPosition = new Vector3(0f, 0f, -0.6f); // the quad is turned flat: its -Z is up
            light.type = LightType.Point;
            light.color = new Color(1f, 0.93f, 0.8f);
            light.range = 2.5f;
            light.intensity = 2f;
            boardAsked = false;
        }

        void WalkStep()
        {
            if (!walking || glow == null) return;
            float pulse = 0.35f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f);
            glow.GetComponent<Renderer>().sharedMaterial.color = Fill(Bone, pulse);
            bool on = c.player == GlowTile && playerRoute.Count == 0 && (playerShown - World(GlowTile)).sqrMagnitude < 0.01f;
            if (!on) boardAsked = false;
            else if (!boardAsked && choice == null && !busy) { boardAsked = true; OpenChoice("board"); }
        }

        void BoardNext()
        {
            int hp = Mathf.Min(MaxHpCarry, c.hp + MaxHpCarry / 2); // half your health back
            StartCar(endless, carIndex, hp);
        }

        // ---- The centre panel: pause, board the next car ----

        void OpenChoice(string which)
        {
            choice = which;
            hud.ShowPause(true, which == "board" ? NextName() : "Paused",
                which == "board" ? "Not yet" : "Resume", // each panel's way out is a line (Resume, Not yet)
                which == "board" ? null : WhereName());
        }

        // Under PAUSED: "The Royal Parallel – Night coach"; in Endless, the endless car's number.
        string WhereName() => walking ? "Between cars" : endless ? $"Endless – car {carIndex}"
            : $"{Train.TrainNames[Train.TrainOf(carIndex)]} – {car.name}";

        void CloseChoice()
        {
            choice = null;
            hud.ShowPause(false);
        }

        string NextName() => endless ? $"Endless car {carIndex}"
            : carIndex % Train.TrainCars == 0 ? $"{Train.TrainNames[Train.TrainOf(carIndex)]} · car 1: {Train.Demo(carIndex).name}"
            : $"Car {carIndex % Train.TrainCars + 1}: {Train.Demo(carIndex).name}";

        string[] ChoiceItems() => choice == "board" ? new[] { "Board", "Not yet" }
            : new[] { "Resume", $"Tutorial tips\t{(tut.Skipped ? "Off" : "On")}", $"Kill cam\t{(KillCamOn ? "On" : "Off")}", "Restart car", "Main menu" };

        // True while the panel is open (it takes the input).
        bool ChoiceStep(Keyboard kb, Pointer mouse)
        {
            if (choice == null) return false;
            var at = mouse != null ? mouse.pos : Vector2.zero;
            int hit = hud.RefreshPause(ChoiceItems(), at);
            if (mouse != null) hud.RefreshButtons(at, mouse.held, mouse.click); // the HUD's hover colours
            bool esc = (kb != null && kb.escapeKey.wasPressedThisFrame) || Pad.Down(GamepadButton.East) || Pad.Down(GamepadButton.Start);
            if (esc) { CloseChoice(); return true; }
            if (kb != null && choice == "board" && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)) hit = 0;
            else if (mouse == null || !mouse.click) return true;
            switch (choice)
            {
                case "board":
                    if (hit == 0) { CloseChoice(); BoardNext(); }
                    else if (hit == 1) CloseChoice();
                    break;
                default:
                    if (hit == 0) CloseChoice();
                    else if (hit == 1) tut.SetTips(tut.Skipped);
                    else if (hit == 2) { save.settings.killCam = !save.settings.killCam; WriteSave(); }
                    else if (hit == 3) { CloseChoice(); RestartCar(); }
                    else if (hit == 4) { CloseChoice(); OpenMenu(); }
                    break;
            }
            return true;
        }

        // ---- Menus: over the real train ----

        const float Pitch = 30f;     // one car to the next along the menu train (26 tiles, end caps and the gap)
        GameObject menuTrain;
        Vector3 menuCamPos; Quaternion menuCamRot;
        readonly List<(Transform car, float x)> menuCars = new List<(Transform, float)>();
        readonly List<List<Light>> statusLamps = new List<List<Light>>();

        // The train the menu train shows (Journey picks it; otherwise the live car's).
        int shownTrain;
        // Journey lays every train out as a row, train 1 on top, the next below it, like one long train wrapped round:
        // stepping between trains glides the camera up and down. Elsewhere only the anchor row is built.
        const float RowGap = 9f; // metres between the rows
        bool allRows;
        int anchorRow;           // the row at the live car's height (its train; an endless or walk-through car: the shown one)
        float RowY(int t) => (anchorRow - t) * RowGap;
        // Which slot of its train the live carriage sits in (the menu train is laid out round it, in every row); -1 =
        // none (an endless or walk-through car: it sits just before slot 0).
        int LiveSlot => walking || endless || Train.TrainOf(carIndex) != anchorRow ? -1 : carIndex % Train.TrainCars;
        float SlotX(int k) => (k - LiveSlot) * Pitch;
        int NextDemo => System.Array.IndexOf(save.cleared, false) is int i && i >= 0 ? i : Train.Cars; // across all three trains
        bool TrainOpen(int t) => t * Train.TrainCars <= NextDemo; // its first car cleared or next to play

        // The shown train's five cars side by side, empty (no people, no props), the live car's slot left to the live
        // car. Lit by progress: red lamps cleared, white the next to play, dark the cars ahead.
        void BuildMenuTrain(bool rows = false)
        {
            if (menuTrain) Destroy(menuTrain);
            menuCars.Clear();
            statusLamps.Clear();
            allRows = rows;
            anchorRow = !walking && !endless ? Train.TrainOf(Mathf.Min(carIndex, Train.Cars - 1)) : shownTrain;
            menuRows.Clear();
            menuTrain = new GameObject("Menu Train");
            var kit = useTrainKit ? Resources.Load<TrainKit>("Kit/TrainKit") : null;
            for (int row = 0; row < Train.Trains; row++)
            for (int k = 0; k < Train.TrainCars; k++)
            {
                if (!rows && row != anchorRow) continue;
                int g = row * Train.TrainCars + k;
                var t = new GameObject($"Train {row + 1} Car {k + 1}").transform;
                t.SetParent(RowRoot(row), false);
                t.localPosition = new Vector3(SlotX(k), RowY(row), 0f);
                var lit = new List<Light>();
                if (row == anchorRow) { menuCars.Add((t, SlotX(k))); statusLamps.Add(lit); } // the Options car is in this row
                if ((row != anchorRow || k != LiveSlot) && kit)
                {
                    var def = Train.Demo(g);
                    BuildKitCarriage(kit, new Carriage(def.map, tuning, 1), def.map, def.kind, t, false, row, def.name);
                }
                bool cleared = save.cleared[g], next = g == NextDemo;
                if (!cleared && !next) continue;
                foreach (float x in new[] { 4f, 12.5f, 21f })
                {
                    var l = new GameObject("Menu Lamp").AddComponent<Light>();
                    l.transform.SetParent(t, false);
                    l.transform.localPosition = new Vector3(x, 2.1f, -2f);
                    l.type = LightType.Point;
                    l.color = cleared ? new Color(0.9f, 0.12f, 0.08f) : new Color(1f, 0.95f, 0.85f);
                    l.intensity = 2.5f;
                    l.range = 9f;
                    l.shadows = LightShadows.None;
                    lit.Add(l);
                }
            }
            BuildSettingsCar(kit);
        }

        // Each train's row under its own object, so the other trains can be hidden outside Journey.
        readonly Dictionary<int, Transform> menuRows = new Dictionary<int, Transform>();
        Transform RowRoot(int row)
        {
            if (!menuRows.TryGetValue(row, out var r) || !r)
            {
                r = menuRows[row] = new GameObject($"Train {row + 1}").transform;
                r.SetParent(menuTrain.transform, false);
            }
            return r;
        }
        void ShowRows(bool all)
        {
            foreach (var kv in menuRows)
                if (kv.Value) kv.Value.gameObject.SetActive(all || kv.Key == anchorRow);
        }

        // The menu train shows train `t` (rebuilt if it was showing another).
        void ShowTrain(int t)
        {
            shownTrain = t;
            if (!allRows || !menuTrain) BuildMenuTrain(true); // every row, once; then stepping only moves the camera
        }

        // ---- The settings carriage (20.3): the Options screens look into a car of its own, below the menu train ----
        // Three rooms split by partitions: audio (two gramophones, music on the left, sound effects on the right, a spot
        // over each dimmed to its volume; the room's lamps are the master volume), graphics (the large painting on the far
        // wall) and gameplay (a seat booth with its table, a dining table with its lamp). Clicking a setting (not hovering)
        // turns the camera to its room.
        static readonly string[] SettingsMap =
        {
            "..G..G..W.._.....W.St.S...",
            "........W........W.S..S...",
            "P.........................",
            "........W........W...T....",
            "........W........W........",
        };
        static readonly float[] RoomMid = { 3.5f, 12.5f, 21.5f }; // audio, graphics, gameplay (tile x)
        const float SettingsDrop = 40f; // metres under the menu train: out of every other screen's view
        static Vector3 SettingsAt => new Vector3(0f, -SettingsDrop, 0f);
        int optionsRoom = -1; // the room the camera looks into (-1: the whole car)
        Transform settingsCar;
        // One light per setting, its brightness the setting's level (0-1) times its own maximum (20.3).
        readonly List<(Light light, System.Func<float> level, float max)> settingLights = new List<(Light, System.Func<float>, float)>();

        void BuildSettingsCar(TrainKit kit)
        {
            settingLights.Clear();
            var t = settingsCar = new GameObject("Settings Car").transform;
            t.SetParent(menuTrain.transform, false);
            t.localPosition = SettingsAt;
            if (kit) BuildKitCarriage(kit, new Carriage(SettingsMap, tuning, 1), SettingsMap, CarKind.Dining, t, false, 0, "Settings");
            // An ashtray on the booth table (tile 20, 0; the table's top 0.721 m up).
            if (kit && kit.Get("Prop_Ashtray_Cigar") is GameObject ashtray)
            {
                var a = Instantiate(ashtray, t, false);
                a.transform.localPosition = new Vector3(20f, 0.722f, -0.05f);
                a.transform.localRotation = Quaternion.Euler(0f, 30f, 0f);
            }
            Light Lamp(string name, Vector3 at, LightType type, float range, System.Func<float> level, float max, Vector3? aim = null)
            {
                var l = new GameObject(name).AddComponent<Light>();
                l.transform.SetParent(t, false);
                l.transform.localPosition = at;
                l.type = type;
                l.range = range;
                l.color = new Color(1f, 0.88f, 0.7f);
                l.shadows = LightShadows.None;
                if (type == LightType.Spot)
                {
                    l.transform.localRotation = Quaternion.LookRotation(aim ?? Vector3.down);
                    l.spotAngle = 50f;
                    l.innerSpotAngle = 25f;
                }
                settingLights.Add((l, level, max));
                return l;
            }
            // Audio: the room's two lamps are the master volume; a spot over each gramophone its volume.
            Lamp("Master Volume Lamp", new Vector3(1.5f, 2.4f, -2f), LightType.Point, 6f, () => save.settings.masterVolume, 2.6f);
            Lamp("Master Volume Lamp", new Vector3(6f, 2.4f, -2f), LightType.Point, 6f, () => save.settings.masterVolume, 2.6f);
            Lamp("Music Spot", new Vector3(2f, 2.8f, -0.2f), LightType.Spot, 4f, () => save.settings.musicVolume, 7f);
            Lamp("Sound Effects Spot", new Vector3(5f, 2.8f, -0.2f), LightType.Spot, 4f, () => save.settings.sfxVolume, 7f);
            // Graphics: the picture's spot is the window mode (bright fullscreen, dim windowed); the room lamp the resolution.
            Lamp("Window Mode Spot", new Vector3(11f, 2.6f, -1.4f), LightType.Spot, 4f, () => Windowed(save.settings) ? 0.35f : 1f, 3f, new Vector3(0f, -0.6f, 1f));
            Lamp("Resolution Lamp", new Vector3(12.5f, 2.4f, -2.5f), LightType.Point, 7f, ResolutionLevel, 2.2f);
            // Gameplay: the dining table's lamp is the kill cam (on / off), a spot over the booth table the kill cam chance,
            // the room lamp the slow motion (slower = brighter), a lamp by the far door the enemy turn speed.
            Lamp("Kill Cam Table Lamp", new Vector3(21f, 1.05f, -3f), LightType.Point, 2f, () => save.settings.killCam ? 1f : 0f, 0.35f);
            Lamp("Kill Cam Chance Spot", new Vector3(20f, 2.6f, -0.6f), LightType.Spot, 3.5f, () => save.settings.killCam ? save.settings.killCamChance : 0f, 4f);
            Lamp("Slow Motion Lamp", new Vector3(20.5f, 2.4f, -2f), LightType.Point, 6f, () => 1f - save.settings.killCamSlowMo + 0.25f, 1.6f);
            Lamp("Enemy Speed Lamp", new Vector3(24.5f, 2.4f, -2f), LightType.Point, 4f, () => (Mathf.Clamp(save.settings.enemySpeed, 0, 2) + 1) / 3f, 1.8f);
        }

        // The window's size among the ones it can take (0-1; fullscreen: 1).
        float ResolutionLevel()
        {
            var s = save.settings;
            if (!Windowed(s)) return 1f;
            var sizes = Screen.resolutions.Select(r => (r.width, r.height)).Distinct()
                .Where(r => r.width < Display.main.systemWidth && r.height < Display.main.systemHeight).ToList();
            int i = sizes.IndexOf((s.width, s.height));
            return sizes.Count == 0 || i < 0 ? 1f : (i + 1f) / sizes.Count;
        }

        // The settings carriage's lights show the levels, one light per setting; the car is only there on the Options screens.
        void SyncSettingLamps(bool showing)
        {
            if (settingsCar) settingsCar.gameObject.SetActive(showing);
            if (!showing) return;
            foreach (var (light, level, max) in settingLights) if (light) light.intensity = max * Mathf.Clamp01(level());
        }

        void OpenMenu()
        {
            if (busy) return;
            CloseChoice();
            phase = Phase.Menu;
            screen = MenuScreen.Start;
            hud.SetVisible(false);
            hud.ShowMenu(true);
            if (!endless) shownTrain = Train.TrainOf(Mathf.Min(carIndex, Train.Cars - 1));
            BuildMenuTrain();
            menuCamPos = cam.transform.position;
            menuCamRot = cam.transform.rotation;
        }

        // The camera for the current screen: Start over the saved car, Options over the next car along, Journey
        // pulled out side-on to the whole train. It glides between them (and drifts slowly).
        (Vector3 pos, Quaternion rot) MenuPose()
        {
            float drift = Mathf.Sin(Time.unscaledTime * 0.08f) * 1.5f;
            if (screen == MenuScreen.Journey)
            {
                // Side-on, closed in on the picked car (its neighbours still in view, to pick them).
                float mid = (journeyPick >= 0 ? SlotX(journeyPick) : (SlotX(0) + SlotX(Train.TrainCars - 1)) / 2f) + (Map[0].Length - 1) / 2f;
                float back = journeyPick >= 0 ? journeyZoom : 95f;
                float y = allRows ? RowY(shownTrain) : 0f;
                var look = new Vector3(mid, 0.6f + y, -2f);
                var pos = new Vector3(mid + drift * back / 95f, 7f * back / 95f + 1f + y, -2f - back);
                return (pos, Quaternion.LookRotation(look - pos));
            }
            if (screen == MenuScreen.Options || screen == MenuScreen.Controls || screen == MenuScreen.ResetData)
            {
                // The settings carriage: the whole car, or the room of the setting last clicked, closer in.
                bool room = optionsRoom >= 0 && screen == MenuScreen.Options;
                var at = SettingsAt + new Vector3(room ? RoomMid[optionsRoom] : (SettingsMap[0].Length - 1) / 2f + drift, 0.4f, -2f);
                var look = Quaternion.Euler(room ? 38f : 50f, 0f, 0f);
                return (at - look * Vector3.forward * (room ? 9f : 24f), look);
            }
            int slot = LiveSlot >= 0 ? LiveSlot : -1;
            float x = slot >= 0 ? SlotX(slot) : 0f; // the live car (an endless or walk-through car sits at 0)
            var focusAt = new Vector3(x + (Map[0].Length - 1) / 2f + drift, 0f, -2f);
            var rot = Quaternion.Euler(50f, 0f, 0f);
            return (focusAt - rot * Vector3.forward * 24f, rot);
        }

        void MenuCamera()
        {
            var (pos, rot) = MenuPose();
            float k = 1f - Mathf.Exp(-2.2f * Time.unscaledDeltaTime);
            menuCamPos = Vector3.Lerp(menuCamPos, pos, k);
            menuCamRot = Quaternion.Slerp(menuCamRot, rot, k);
            cam.transform.SetPositionAndRotation(menuCamPos, menuCamRot);
        }

        // From the menu straight down into the live car, then play.
        IEnumerator Enter()
        {
            phase = Phase.Entering;
            hud.ShowMenu(false);
            if (menuTrain) menuTrain.SetActive(false); // the other cars go as soon as a level is picked; only the live car is dived into
            var rot = Quaternion.Euler(55f, 0f, 0f);
            focus = playerShown;
            camDistance = 12f;
            camTarget = null;
            Vector3 p0 = cam.transform.position, p1 = root.TransformPoint(focus) - rot * Vector3.forward * camDistance;
            var r0 = cam.transform.rotation;
            for (float t = 0f; t < 1.1f; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / 1.1f);
                cam.transform.SetPositionAndRotation(Vector3.Lerp(p0, p1, k), Quaternion.Slerp(r0, rot, k));
                yield return null;
            }
            cam.transform.rotation = rot;
            if (menuTrain) Destroy(menuTrain);
            menuCars.Clear();
            phase = Phase.Play;
            hud.SetVisible(true);
            if (c.Round <= 1 && c.history.Count == 0)
            {
                if (walking) WalkCard();
                else hud.ShowCard(CarLabel(), car.name, "Time to collect.", null, 3f, true);
            }
        }

        // Start into a car from the menu: rebuilt fresh (or kept, to continue), then the camera dives in. `slot`: the
        // menu train car being played (Journey). The new car is built where the live one was, so the menu train is
        // laid out again round it and the camera moved by the same amount: nothing jumps, and the dive goes down
        // into the car that was picked.
        void Dive(System.Action setUp, int slot = -1)
        {
            // The live car always sits at 0; the picked car may be in another row.
            var from = slot >= 0 ? new Vector3(SlotX(slot), allRows ? RowY(shownTrain) : 0f, 0f) : Vector3.zero;
            setUp?.Invoke();
            if (from.sqrMagnitude > 1e-4f)
            {
                BuildMenuTrain(allRows);
                cam.transform.position -= from;
                menuCamPos -= from;
            }
            StartCoroutine(Enter());
        }

        string ContinueText()
        {
            var r = save.run;
            string where = $"train {Train.TrainOf(r.car) + 1}, car {r.car % Train.TrainCars + 1}";
            if (r.walk) return r.endless ? $"Continue\t· before endless car {r.car}" : $"Continue\t· before {where}";
            return r.endless ? $"Continue\t· endless car {r.car}, turn {r.turn}" : $"Continue\t· {where}, turn {r.turn}";
        }

        void MenuStep(Keyboard kb, Pointer mouse)
        {
            MenuCamera();
            ShowRows(screen == MenuScreen.Journey); // the other trains only in Journey
            SyncSettingLamps(screen == MenuScreen.Options || screen == MenuScreen.Controls || screen == MenuScreen.ResetData);
            if (screen != MenuScreen.Options && screen != MenuScreen.Controls && screen != MenuScreen.ResetData) optionsRoom = -1; // the whole car next time
            var at = mouse != null ? mouse.pos : Vector2.zero;
            bool click = mouse != null && mouse.click;
            bool back = (kb != null && kb.escapeKey.wasPressedThisFrame) || Pad.Down(GamepadButton.East);
            bool held = mouse != null && mouse.held;
            bool down = mouse != null && mouse.rclick; // right-click: a volume down
            switch (screen)
            {
                case MenuScreen.Start:
                {
                    // First play: just board, options and quit; Journey and Endless once you've boarded (or an older save has progress).
                    bool firstPlay = !save.played && BackdropIsEmpty && !save.cleared.Contains(true);
                    bool shortMenu = firstPlay || Demo; // the demo: car 1 only, no Journey or Endless
                    var items = shortMenu ? new[] { BackdropIsEmpty ? "Board the train" : ContinueText(), "Options", "Quit" }
                        : new[] { BackdropIsEmpty ? "Board the train" : ContinueText(), "Journey", "Endless", "Options", "Quit" };
                    int hit = hud.RefreshMenu(true, null, items, null, null, at);
                    if (!click) break;
                    if (shortMenu && hit > 0) hit += 2; // same actions, Journey and Endless skipped
                    if (hit == 0) Dive(BackdropIsEmpty ? () => StartCar(false, Demo ? 0 : Mathf.Min(NextDemo, Train.Cars - 1), MaxHpCarry) : (System.Action)null); // nothing saved: the next car to clear
                    else if (hit == 1)
                    {
                        screen = MenuScreen.Journey;
                        int at0 = Mathf.Min(NextDemo, Train.Cars - 1);
                        ShowTrain(Train.TrainOf(at0));
                        journeyPick = at0 % Train.TrainCars;
                    }
                    else if (hit == 2) Dive(() => StartCar(true, 1, MaxHpCarry));
                    else if (hit == 3) screen = MenuScreen.Options;
                    else if (hit == 4) Quit();
                    break;
                }
                case MenuScreen.Journey:
                {
                    // The shown train's five cars (journeyPick: the slot in it); the second line steps to the next train.
                    int next = NextDemo, first = shownTrain * Train.TrainCars;
                    bool open = TrainOpen(shownTrain);
                    var states = Enumerable.Range(0, Train.TrainCars).Select(k => save.cleared[first + k] ? 2 : first + k == next ? 1 : 0).ToArray();
                    var names = Enumerable.Range(0, Train.TrainCars).Select(k => $"{k + 1}  {Train.Demo(first + k).name}").ToArray();
                    var screenAt = Enumerable.Range(0, Train.TrainCars).Select(k =>
                    {
                        var p = cam.WorldToScreenPoint(new Vector3(SlotX(k) + 12.5f, -0.6f + RowY(shownTrain), -4.6f));
                        return new Vector2(p.x, p.y);
                    }).ToArray();
                    // Under each name its fewest turns against the target; the stamp over each car done within it (20.9).
                    var bests = Enumerable.Range(0, Train.TrainCars).Select(k =>
                        (save.fewestTurns[first + k] > 0 ? $"Best {save.fewestTurns[first + k]} turns" : "No run yet") + $"  ·  target {Train.Demo(first + k).targetTurns}").ToArray();
                    var stamps = Enumerable.Range(0, Train.TrainCars).Select(k =>
                    {
                        if (!InTarget(first + k)) return (Vector2?)null;
                        var p = cam.WorldToScreenPoint(new Vector3(SlotX(k) + 12.5f, 3f + RowY(shownTrain), -2f)); // over the roof's middle
                        return p.z > 0f ? new Vector2(p.x, p.y) : (Vector2?)null;
                    }).ToArray();
                    int over = hud.RefreshJourney(screenAt, names, states, journeyPick, at, bests, stamps);
                    bool again = click && over >= 0 && over == journeyPick; // clicking the picked car plays it, like a double click
                    if (click && over >= 0) journeyPick = over;
                    int pickAt = first + journeyPick;
                    var pick = Train.Demo(pickAt);
                    bool cleared = save.cleared[pickAt], isNext = pickAt == next;
                    bool resumable = isNext && save.run != null && !save.run.endless && save.run.car == pickAt;
                    string action = cleared ? "Replay" : isNext ? (resumable ? "Continue" : "Board") : "Not yet";
                    // Every train is a line of its own (the shown one bright); a locked one can be looked at, not played.
                    var trainLines = Enumerable.Range(0, Train.Trains)
                        .Select(t => $"Train {t + 1}\t{Train.TrainNames[t]}{(TrainOpen(t) ? "" : " (locked)")}");
                    var info = $"<b>{journeyPick + 1}. {pick.name}</b>\n{pick.blurb}\n\nBest ticket: {Ticket(save.best[pickAt])}" +
                               (open ? "" : $"\n\nClear {Train.TrainNames[shownTrain - 1]} to board this train.");
                    var lines = new[] { action }.Concat(trainLines).Append("Back").ToArray();
                    var on = lines.Select((_, i) => i != 0 || cleared || isNext).ToArray();
                    int hit = hud.RefreshMenu(false, "Journey", lines, on, info, at, held, 1 + shownTrain);
                    int backAt = lines.Length - 1;
                    if (back || (click && (hit == backAt))) { screen = MenuScreen.Start; break; }
                    if (click && hit >= 1 && hit < backAt && hit - 1 != shownTrain) // another train: the camera glides up or down to it
                    {
                        int t = hit - 1;
                        ShowTrain(t);
                        journeyPick = TrainOpen(t) ? Mathf.Clamp(next - t * Train.TrainCars, 0, Train.TrainCars - 1) : 0;
                        break;
                    }
                    if ((again || (click && hit == 0)) && (cleared || isNext))
                    {
                        int k = journeyPick;
                        Dive(resumable ? (System.Action)null : () => StartCar(false, pickAt, MaxHpCarry), k);
                    }
                    break;
                }
                case MenuScreen.Options:
                {
                    var s = save.settings;
                    bool windowed = Windowed(s);
                    string modeName = windowed ? "Windowed" : "Fullscreen";
                    int w = s.width > 0 ? s.width : Screen.width, h = s.height > 0 ? s.height : Screen.height;
                    if (!windowed) (w, h) = (Display.main.systemWidth, Display.main.systemHeight); // fullscreen: the desktop's own
                    var items = new[]
                    {
                        // By room (20.3): audio, graphics, gameplay.
                        $"Master volume\t{Mathf.RoundToInt(100 * s.masterVolume)}%", $"Music volume\t{Mathf.RoundToInt(100 * s.musicVolume)}%", $"Sound effects\t{Mathf.RoundToInt(100 * s.sfxVolume)}%",
                        $"Window\t{modeName}", windowed ? $"Resolution\t{w} x {h}" : $"Resolution\t{w} x {h} (screen)",
                        $"Kill cam\t{(s.killCam ? "On" : "Off")}", $"Kill cam chance\t{Mathf.RoundToInt(100 * s.killCamChance)}%",
                        $"Kill cam slow motion\t{s.killCamSlowMo:0.##}x", $"Enemy turn speed\t{EnemySpeeds[Mathf.Clamp(s.enemySpeed, 0, 2)]}",
                        "Controls", "Back",
                    };
                    int hit = hud.RefreshMenu(false, "Options", items, null, Pad.Active ? "Volumes: right to turn up, left to turn down." : "Volumes: click to turn up, right-click to turn down.", at, held, -1, "Reset data");
                    if (click && hit == -3) { screen = MenuScreen.ResetData; break; }
                    if (back || (click && (hit == 10))) { screen = MenuScreen.Start; break; }
                    if ((click || down) && hit >= 0 && hit <= 8) optionsRoom = hit <= 2 ? 0 : hit <= 4 ? 1 : 2; // the camera turns to its room
                    if ((click || down) && hit >= 0 && hit <= 2) // 10% steps, wrapping round
                    {
                        float Step(float v) => Mathf.Repeat(Mathf.Round(v * 10f) + (down ? -1f : 1f), 11f) / 10f;
                        if (hit == 0) AudioListener.volume = s.masterVolume = Step(s.masterVolume);
                        else if (hit == 1) s.musicVolume = Step(s.musicVolume);
                        else { s.sfxVolume = Step(s.sfxVolume); UiSfx("MenuSwipe"); } // a sample at the new level
                        WriteSave();
                        break;
                    }
                    if (!click) break;
                    if (hit == 5) s.killCam = !s.killCam;
                    else if (hit == 6) s.killCamChance = Chances[(System.Array.IndexOf(Chances, s.killCamChance) + 1) % Chances.Length];
                    else if (hit == 7) s.killCamSlowMo = SlowMos[(System.Array.IndexOf(SlowMos, s.killCamSlowMo) + 1) % SlowMos.Length];
                    else if (hit == 8) s.enemySpeed = (s.enemySpeed + 1) % EnemySpeeds.Length;
                    else if (hit == 3)
                    {
                        s.windowMode = (int)(windowed ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
                        if (!windowed && (s.width <= 0 || s.width >= Display.main.systemWidth)) // first window: the biggest that fits
                        {
                            var fit = Screen.resolutions.Where(r => r.width < Display.main.systemWidth && r.height < Display.main.systemHeight)
                                .OrderBy(r => r.width * r.height).LastOrDefault();
                            if (fit.width > 0) (s.width, s.height) = (fit.width, fit.height);
                        }
                    }
                    else if (hit == 4)
                    {
                        if (!windowed) break; // fullscreen always uses the screen's own resolution
                        var sizes = Screen.resolutions.Select(r => (r.width, r.height)).Distinct()
                            .Where(r => r.width < Display.main.systemWidth && r.height < Display.main.systemHeight).ToList(); // a window smaller than the desktop
                        if (sizes.Count > 0)
                        {
                            int i = sizes.IndexOf((w, h));
                            (s.width, s.height) = sizes[(i + 1) % sizes.Count];
                        }
                    }
                    else if (hit == 9) { screen = MenuScreen.Controls; break; }
                    else break;
                    ApplySettings();
                    WriteSave();
                    break;
                }
                case MenuScreen.ResetData:
                {
                    // The warning: everything goes, for good.
                    const string warning = "This deletes all your progress: the saved run, the cars you've cleared, your best tickets, " +
                                           "your settings and the tutorial tips you've seen.\n\nIt can't be undone.";
                    int hit = hud.RefreshMenu(false, "Reset data?", new[] { "Reset everything", "Cancel" }, null, warning, at, held, 0);
                    if (back || (click && (hit == 1))) { screen = MenuScreen.Options; break; }
                    if (click && hit == 0) { ResetData(); screen = MenuScreen.Start; }
                    break;
                }
                case MenuScreen.Controls:
                {
                    int hit = hud.RefreshMenu(false, "Controls", new[] { "Back" }, null, null, at, held); // the key boxes beside it
                    if (back || (click && (hit == 0))) screen = MenuScreen.Options;
                    break;
                }
            }
        }

        // Greybox stand-ins for the dining car and baggage hold, until their art arrives: tables with chairs tucked
        // under (cloth white), the bar counter, mail sacks, crates, and the safe's cage of heavy beams with gaps.
        void Greybox(Carriage car, string[] map, Transform parent, TrainKit kit = null, List<Transform> bulbs = null)
        {
            var modelled = kit ? DiningModels(car, map, parent, kit, bulbs) : new HashSet<Cell>();
            Color cloth = new Color(0.86f, 0.83f, 0.76f), wood = new Color(0.3f, 0.19f, 0.11f), sack = new Color(0.55f, 0.48f, 0.34f),
                crate = new Color(0.5f, 0.36f, 0.2f), beam = new Color(0.25f, 0.16f, 0.09f), metal = new Color(0.62f, 0.6f, 0.56f);
            for (int x = 0; x < car.W; x++)
                for (int y = 0; y < car.H; y++)
                {
                    var at = World(new Cell(x, y));
                    if (modelled.Contains(new Cell(x, y))) continue;
                    switch (map[y][x])
                    {
                        case 'T':
                            Box(at + Vector3.up * 0.37f, new Vector3(0.9f, 0.74f, 0.9f), cloth, solid: true, parent: parent);
                            foreach (float side in new[] { -1f, 1f }) // chairs pushed in under the table: they block nothing
                            {
                                Box(at + new Vector3(side * 0.28f, 0.23f, 0f), new Vector3(0.32f, 0.46f, 0.4f), wood, parent: parent);
                                Box(at + new Vector3(side * 0.47f, 0.62f, 0f), new Vector3(0.05f, 0.5f, 0.4f), wood, parent: parent);
                            }
                            break;
                        case 'O':
                            // A round table across its 2x2 block (drawn once, from its top-left tile), chairs at four sides.
                            if (x > 0 && map[y][x - 1] == 'O' || y > 0 && map[y - 1][x] == 'O') break;
                            var mid = at + new Vector3(0.5f, 0f, -0.5f);
                            Box(mid + Vector3.up * 0.37f, new Vector3(1.7f, 0.37f, 1.7f), cloth, PrimitiveType.Cylinder, solid: true, parent: parent);
                            foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                            {
                                Box(mid + d * 0.62f + Vector3.up * 0.23f, new Vector3(0.36f, 0.46f, 0.36f), wood, parent: parent);
                                Box(mid + d * 0.84f + Vector3.up * 0.62f, d.x != 0 ? new Vector3(0.05f, 0.5f, 0.4f) : new Vector3(0.4f, 0.5f, 0.05f), wood, parent: parent);
                            }
                            break;
                        case 'D': // the dining cart: a trolley with two trays
                            Box(at + Vector3.up * 0.3f, new Vector3(0.8f, 0.05f, 0.5f), metal, solid: true, parent: parent);
                            Box(at + Vector3.up * 0.8f, new Vector3(0.8f, 0.05f, 0.5f), metal, solid: true, parent: parent);
                            foreach (float sx in new[] { -0.37f, 0.37f })
                                foreach (float sz in new[] { -0.22f, 0.22f })
                                    Box(at + new Vector3(sx, 0.45f, sz), new Vector3(0.04f, 0.9f, 0.04f), metal, parent: parent);
                            Box(at + Vector3.up * 0.9f, new Vector3(0.5f, 0.15f, 0.3f), cloth, parent: parent);
                            break;
                        case 'B': Box(at + Vector3.up * 0.53f, new Vector3(0.96f, 1.06f, 0.7f), wood, solid: true, parent: parent); break;
                        case 'M': Box(at + Vector3.up * 0.3f, new Vector3(0.75f, 0.6f, 0.7f), sack, solid: true, parent: parent); break;
                        case 'X':
                        case 'x':
                            Box(at + Vector3.up * 0.45f, new Vector3(0.94f, 0.9f, 0.94f), crate, solid: true, parent: parent);
                            Box(at + new Vector3(0.05f, 1.25f, -0.04f), new Vector3(0.75f, 0.7f, 0.75f), crate * 0.85f, solid: true, parent: parent);
                            break;
                        case 'C':
                            // Bars along every side facing out of the cage, a beam across the top.
                            foreach (var d in new[] { new Cell(1, 0), new Cell(-1, 0), new Cell(0, 1), new Cell(0, -1) })
                            {
                                var n = new Cell(x + d.x, y + d.y);
                                if (car.InBounds(n) && map[n.y][n.x] == 'C') continue;
                                var edge = new Vector3(d.x, 0f, -d.y) * 0.46f;
                                var along = new Vector3(-edge.z, 0f, edge.x).normalized;
                                for (int k = -2; k <= 2; k++)
                                    Box(at + edge + along * (k * 0.22f) + Vector3.up * 1.1f, new Vector3(0.07f, 2.2f, 0.07f), beam, solid: true, parent: parent);
                                Box(at + edge + Vector3.up * 2.15f, new Vector3(Mathf.Lerp(0.1f, 0.96f, Mathf.Abs(along.x)), 0.1f, Mathf.Lerp(0.1f, 0.96f, Mathf.Abs(along.z))), beam, parent: parent);
                            }
                            break;
                    }
                }
        }

        // Furniture from the kit, each fitted to its tiles. Dining car (Train Assets/Dining): tables of 1, 2
        // (straight) or 3 (L) 'T' tiles, the 2x2 round table, the cart, the L bar (4 + 1). Baggage hold (Train
        // Assets/Baggage): a crate stack per crate tile and a sack pile per mail sack tile (variant and quarter turn
        // from the tile), the safe's cage on a 3 x 2 block against a wall. Returns the tiles they cover; any other
        // shape keeps the greybox.
        HashSet<Cell> DiningModels(Carriage car, string[] map, Transform parent, TrainKit kit, List<Transform> bulbs)
        {
            var done = new HashSet<Cell>();
            var seen = new HashSet<Cell>();
            for (int y = 0; y < car.H; y++)
                for (int x = 0; x < car.W; x++)
                {
                    char ch = map[y][x];
                    var start = new Cell(x, y);
                    if ("TOBDXxMC".IndexOf(ch) < 0 || seen.Contains(start)) continue;
                    bool single = "XxM".IndexOf(ch) >= 0; // one model per tile
                    var group = single ? new HashSet<Cell> { start } : TileGroup(map, start, ch);
                    seen.UnionWith(group);
                    string model = null;
                    var pos = World(start);
                    var rot = Quaternion.identity;
                    bool mirror = false;
                    int hash = (x * 73856093) ^ (y * 19349663);
                    if (single)
                    {
                        model = ch == 'M' ? (hash & 1) == 0 ? "Mail_Sacks_A" : "Mail_Sacks_B" : "Crate_Stack_" + "ABC"[(hash & 0x7fffffff) % 3];
                        rot = Quaternion.Euler(0f, 90f * ((hash >> 3) & 3), 0f);
                    }
                    else if (ch == 'C')
                    {
                        // The safe's cage: a full 3 x 2 block along a wall row, its back (local +Z) to that wall.
                        int x0 = group.Min(g => g.x), x1 = group.Max(g => g.x), y0 = group.Min(g => g.y), y1 = group.Max(g => g.y);
                        bool atWall = y0 == 0 || y1 == car.H - 1;
                        if (group.Count == 6 && x1 - x0 == 2 && y1 - y0 == 1 && atWall)
                        {
                            model = "Safe_Cage";
                            pos = group.Aggregate(Vector3.zero, (s, g) => s + World(g)) / 6f;
                            rot = y0 == 0 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
                        }
                    }
                    else if (ch == 'D' && group.Count == 1) model = "Dining_Cart"; // long side along the car
                    else if (ch == 'O' && group.Count == 4)
                    {
                        model = "Dining_Table_Round";
                        pos = group.Aggregate(Vector3.zero, (s, g) => s + World(g)) / 4f;
                    }
                    else if (ch == 'T' && group.Count == 1) model = "Dining_Table_1";
                    else if (ch == 'T' && group.Count == 2)
                    {
                        model = "Dining_Table_2";
                        var a = group.OrderBy(g => g.x + g.y).First();
                        pos = World(a);
                        var d1 = World(group.First(g => g != a)) - pos;
                        rot = Quaternion.LookRotation(Vector3.Cross(d1, Vector3.up)); // local +X along the table
                    }
                    else if ((ch == 'T' && group.Count == 3) || (ch == 'B' && group.Count == 5))
                    {
                        // An L: the corner has neighbours both ways; local +X runs along the long arm, local -Z the other
                        // (the bar's short leg: local +Z, back to the wall).
                        var dirs = new[] { new Cell(1, 0), new Cell(-1, 0), new Cell(0, 1), new Cell(0, -1) };
                        int Arm(Cell from, Cell d) { int n = 0; while (group.Contains(new Cell(from.x + d.x * (n + 1), from.y + d.y * (n + 1)))) n++; return n; }
                        foreach (var corner in group)
                        {
                            var arms = dirs.Where(d => Arm(corner, d) > 0).OrderByDescending(d => Arm(corner, d)).ToList();
                            if (arms.Count != 2 || arms[0].x == -arms[1].x && arms[0].y == -arms[1].y) continue;
                            int a1 = Arm(corner, arms[0]), a2 = Arm(corner, arms[1]);
                            if (a1 + a2 + 1 != group.Count || (ch == 'B' ? a1 != 3 || a2 != 1 : a1 != 1 || a2 != 1)) break;
                            model = ch == 'B' ? "Bar_L" : "Dining_Table_L";
                            pos = World(corner);
                            Vector3 Dir(Cell d) => new Vector3(d.x, 0f, -d.y);
                            Vector3 d1 = Dir(arms[0]), d2 = Dir(arms[1]);
                            rot = Quaternion.LookRotation(ch == 'B' ? d2 : -d2);
                            if (Vector3.Dot(rot * Vector3.right, d1) < 0.5f)
                            {
                                if (ch == 'B') mirror = true; // the bar isn't symmetric: its mirror image
                                else rot = Quaternion.LookRotation(-d1); // the L table is: swap its arms
                            }
                            break;
                        }
                    }
                    // Each table shape has three looks (_B, _C: its chairs and settings laid differently), one per table.
                    if (model != null && model.StartsWith("Dining_Table"))
                    {
                        string look = model + new[] { "", "_B", "_C" }[(hash >> 5 & 0x7fffffff) % 3];
                        if (kit.Get(look)) model = look;
                    }
                    var prefab = model != null ? kit.Get(model) : null;
                    if (!prefab) continue;
                    var go = Instantiate(prefab, parent);
                    go.transform.localPosition = pos;
                    go.transform.localRotation = rot;
                    if (mirror) go.transform.localScale = new Vector3(-1f, 1f, 1f);
                    // A table's lamp bulb, in the model's own space (the FBX's anchor empties don't get the meshes' axis
                    // conversion, so they're not used): 1.01 m up in the lamp's shade, over the pivot tile (the 2-tile
                    // table: between its tiles).
                    if (bulbs != null && model.StartsWith("Dining_Table"))
                    {
                        var bulb = new GameObject("Lamp Bulb").transform;
                        bulb.SetParent(go.transform, false);
                        bulb.localPosition = new Vector3(model.StartsWith("Dining_Table_2") ? 0.5f : 0f, tableLampHeight, 0f);
                        bulbs.Add(bulb);
                    }
                    done.UnionWith(group);
                }
            return done;
        }

        // Each train's own look (19.33): its wallpaper and curtains swapped in by material name (train 1 keeps the kit's
        // gold-on-black stripes and red velvet; train 2 green paper and ivory curtains; train 3 navy and old gold).
        // And the bar's drinking glasses made see-through (the kit's materials are opaque).
        static readonly string[][] TrainMaterials =
        {
            new string[0],
            new[] { "Trn_Wallpaper", "Trn_Wallpaper_Green", "Trn_Curtain", "Trn_Curtain_Green" },
            new[] { "Trn_Wallpaper", "Trn_Wallpaper_Navy", "Trn_Curtain", "Trn_Curtain_Navy" },
        };
        Material seeThroughGlass;
        void TrainLook(TrainKit kit, Transform parent, int train, bool baggage = false)
        {
            var swaps = new Dictionary<string, Material>();
            var pairs = TrainMaterials[Mathf.Clamp(train, 0, TrainMaterials.Length - 1)];
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                if (kit.Mat(pairs[i + 1]) is Material m) swaps[pairs[i]] = m;
            if (baggage && kit.Mat("Trn_WallPanel") is Material panel) swaps["Trn_Wallpaper"] = panel; // plain wooden walls (19.47)
            foreach (var r in parent.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (!mats[i]) continue;
                    if (swaps.TryGetValue(mats[i].name, out var to)) { mats[i] = to; changed = true; }
                    else if (mats[i].name == "Trn_BarGlass") { mats[i] = SeeThrough(mats[i]); changed = true; }
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        // A transparent copy of a URP Lit material (alpha blended, no depth write), made once.
        Material SeeThrough(Material m)
        {
            if (seeThroughGlass) return seeThroughGlass;
            var g = seeThroughGlass = new Material(m) { name = m.name + " (see-through)" };
            g.SetFloat("_Surface", 1f);
            g.SetFloat("_Blend", 0f);
            g.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            g.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            g.SetFloat("_ZWrite", 0f);
            g.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            g.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            g.SetOverrideTag("RenderType", "Transparent");
            var c = g.HasProperty("_BaseColor") ? g.GetColor("_BaseColor") : Color.white;
            c.a = glassAlpha;
            if (g.HasProperty("_BaseColor")) g.SetColor("_BaseColor", c);
            return g;
        }
        [Range(0f, 1f)] public float glassAlpha = 0.35f; // the bar's drinking glasses: how much of them shows

        // The 4-connected tiles of `ch` around `start`.
        static HashSet<Cell> TileGroup(string[] map, Cell start, char ch)
        {
            var group = new HashSet<Cell> { start };
            var q = new Queue<Cell>(group);
            while (q.Count > 0)
            {
                var p = q.Dequeue();
                foreach (var n in new[] { new Cell(p.x + 1, p.y), new Cell(p.x - 1, p.y), new Cell(p.x, p.y + 1), new Cell(p.x, p.y - 1) })
                    if (n.y >= 0 && n.y < map.Length && n.x >= 0 && n.x < map[0].Length && map[n.y][n.x] == ch && group.Add(n)) q.Enqueue(n);
            }
            return group;
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
