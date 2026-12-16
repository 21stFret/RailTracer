using System.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RailTracer
{
    // The menus' screen layer (on their own canvas, so the HUD can hide under them), keeping the middle clear for
    // the train: the "Red Line" title (or a screen's heading) top left, the menu lines bottom left with a block of
    // text beside them; and for Journey, the car names under the real train with short links between them. No
    // panel behind the lines: the text has a dark glow. The 3D train behind is Game's (GameFlow).
    // Sketch style (Update 19.27): Kalam, each heading and line with its own small fixed tilt, the hover on every
    // line (MenuLine); Journey's car text in a centre-card-style panel; Controls as key boxes.
    public partial class SkillHud
    {
        const float MenuSize = 28f, MenuNote = 18f;
        Canvas menuCanvas;
        Image menuTitle;
        TMP_Text menuHeading, menuInfo;
        RectTransform menuInfoBox, menuControls;
        UIShape[] menuInfoCard;
        readonly List<MenuLine> menuItems = new List<MenuLine>();
        readonly List<MenuLine> journeyNames = new List<MenuLine>();
        readonly List<Image> journeyLinks = new List<Image>();
        readonly List<TMP_Text> journeyBests = new List<TMP_Text>(); // under each car's name: its best run (20.9)
        readonly List<Image> journeyStamps = new List<Image>();     // over each car cleared within its target (20.9)
        MenuLine menuCorner; // a line on its own in the bottom-right corner (Options: Reset data)

        public void BuildMenu()
        {
            menuCanvas = new GameObject("Menus", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
            menuCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            menuCanvas.sortingOrder = 20;
            var scaler = menuCanvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            var root = menuCanvas.transform;

            var top = Rect("Title", root, new Vector2(0f, 1f), new Vector2(64f, -40f), Vector2.zero);
            Column(top, new RectOffset(0, 0, 0, 0), 0f).childAlignment = TextAnchor.UpperLeft;
            Fit(top);
            menuTitle = Rect("Logo", top, Vector2.zero, Vector2.zero, Vector2.zero).gameObject.AddComponent<Image>();
            menuTitle.sprite = Resources.Load<Sprite>("UI/RedLineLogo"); // the "Red Line" logo, 706x315
            menuTitle.preserveAspect = true;
            menuTitle.raycastTarget = false;
            Size(menuTitle.rectTransform, 380f, 170f);
            menuHeading = Text(top, sketchBold, 48, TextAlignmentOptions.TopLeft, Vector2.zero, Vector2.zero);
            menuHeading.fontStyle = FontStyles.UpperCase;
            menuHeading.color = Bone;
            menuHeading.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -2f);
            Glow(menuHeading);

            var bottom = Row("Menu", root, 56f);
            Place(bottom, Vector2.zero, new Vector2(64f, 44f));
            bottom.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.LowerLeft;
            Fit(bottom);
            var col = Rect("Lines", bottom, Vector2.zero, Vector2.zero, Vector2.zero);
            Column(col, new RectOffset(0, 0, 0, 0), 10f).childAlignment = TextAnchor.LowerLeft;
            for (int i = 0; i < 12; i++) menuItems.Add(Line(col, MenuSize, MenuNote, 3f, i)); // Options has 11 (20.1)
            // The text beside the lines; on Journey inside a card (the picked car's name, description, best ticket).
            menuInfoBox = Rect("Info", bottom, Vector2.zero, Vector2.zero, Vector2.zero);
            CardShape(menuInfoBox);
            menuInfoBox.localRotation = Quaternion.identity; // tilted only while it's a card
            menuInfoCard = menuInfoBox.GetComponentsInChildren<UIShape>();
            IgnoreLayout(menuInfoBox);
            Column(menuInfoBox, new RectOffset(0, 0, 0, 0), 0f);
            menuInfo = Text(menuInfoBox, sketch, 18, TextAlignmentOptions.BottomLeft, Vector2.zero, Vector2.zero);
            menuInfo.textWrappingMode = TextWrappingModes.Normal;
            menuInfo.color = Bone;
            Glow(menuInfo);
            menuInfo.gameObject.AddComponent<LayoutElement>().preferredWidth = 460f;
            // Controls: each control as key boxes and what it does (the H panel's list).
            menuControls = Rect("Controls", bottom, Vector2.zero, Vector2.zero, Vector2.zero);
            Column(menuControls, new RectOffset(0, 0, 0, 0), 5f).childAlignment = TextAnchor.LowerLeft;
            ControlRows(menuControls, 15, true);

            var corner = Rect("Corner", root, Vector2.right, new Vector2(-64f, 44f), Vector2.zero);
            menuCorner = Line(corner, MenuSize, MenuNote, 3f, 1, idle: Bright);
            var crt = menuCorner.rt;
            crt.anchorMin = crt.anchorMax = crt.pivot = Vector2.right; // its bottom-right on the corner point
            crt.anchoredPosition = Vector2.zero;
            for (int i = 0; i < Train.TrainCars; i++)
            {
                if (i > 0)
                {
                    var link = Rect("Link", root, Vector2.zero, Vector2.zero, new Vector2(46, 3));
                    var img = link.gameObject.AddComponent<Image>();
                    img.sprite = white;
                    img.raycastTarget = false;
                    journeyLinks.Add(img);
                }
                var n = Line(root, 22, 14, 3f, i + 2);
                n.rt.anchorMin = n.rt.anchorMax = Vector2.zero;
                journeyNames.Add(n);
                var best = SketchLabel(root, "", 13, LockedText);
                best.alignment = TextAlignmentOptions.Center;
                best.characterSpacing = 2f;
                best.rectTransform.anchorMin = best.rectTransform.anchorMax = Vector2.zero;
                best.rectTransform.sizeDelta = new Vector2(320, 20);
                best.raycastTarget = false;
                journeyBests.Add(best);
                var stamp = Icon(root, "stamp", 72, 72);
                stamp.rectTransform.anchorMin = stamp.rectTransform.anchorMax = Vector2.zero;
                stamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -14f + 7f * (i % 3)); // stamped by hand: never quite straight
                stamp.color = new Color(Blood.r, Blood.g, Blood.b, 0.92f);
                journeyStamps.Add(stamp);
            }
            ShowMenu(false);
        }

        // The controls list as rows: key boxes (Kalam) then what each does. glow: over the train (the menu page).
        // Both lists are built; SetPad shows the keyboard's or the pad's.
        void ControlRows(RectTransform parent, float size, bool glow)
        {
            ControlRows(parent, size, glow, ControlsList, keyRows);
            ControlRows(parent, size, glow, PadControlsList, padRows);
            foreach (var r in padRows) r.SetActive(padShown);
        }

        void ControlRows(RectTransform parent, float size, bool glow, (string[] keys, string what)[] list, List<GameObject> into)
        {
            foreach (var (keys, what) in list)
            {
                var row = Row("Row", parent, 14f);
                into.Add(row.gameObject);
                var caps = Row("Keys", row, 4f);
                caps.gameObject.AddComponent<LayoutElement>().minWidth = 96;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (i > 0) SketchLabel(caps, "to", 13, LockedText);
                    var cap = SketchCap(caps, keys[i], 14).text;
                    if (into == padRows) PadLabel(cap, keys[i]);
                }
                var t = Text(row, sketch, size + 2, TextAlignmentOptions.MidlineLeft, Vector2.zero, Vector2.zero);
                t.color = Bone;
                t.text = what;
                if (into == padRows) PadLabel(t, what);
                if (glow) Glow(t);
            }
        }

        public void ShowMenu(bool on) => menuCanvas.gameObject.SetActive(on);

        // The lines the pad's focus moves over, top to bottom, in what's on top: a menu screen (its corner line
        // last), else a tutorial card (Skip, Next), else the centre card. key: which list it is.
        public List<MenuLine> Focusables(out string key)
        {
            var lines = new List<MenuLine>();
            if (menuCanvas.gameObject.activeSelf)
            {
                key = "menu " + (menuTitle.gameObject.activeSelf ? "title" : menuHeading.text);
                lines.AddRange(menuItems.Where(l => l.gameObject.activeSelf));
                if (menuCorner.gameObject.activeSelf) lines.Add(menuCorner);
            }
            else if (TutorialUp)
            {
                key = "tut " + tutText.text;
                lines.Add(tutSkip.GetComponent<MenuLine>());
                lines.Add(tutNext.GetComponent<MenuLine>());
            }
            else if (PauseOpen)
            {
                key = "pause " + pauseHead.text;
                lines.AddRange(pauseItems.Where(l => l.gameObject.activeSelf));
            }
            else key = null;
            return lines;
        }

        // An item's label and note: "Label\tnote" (a tab between them), else no note.
        static (string label, string note) Split(string item)
        {
            int tab = item.IndexOf('\t');
            return tab < 0 ? (item, "") : (item.Substring(0, tab), item.Substring(tab + 1));
        }

        // One frame of a menu screen. title: the "Red Line" title (else `heading`; each submenu's way back is its
        // own Back/Cancel line); enabled: per item (null = all); info: a block of text beside the lines (or null).
        // Returns the enabled line under the mouse, -3 for the corner line, or -1. danger: a line drawn in red, or -1.
        // corner: a red line on its own in the bottom-right corner (null: none). An item's note follows a tab.
        public int RefreshMenu(bool showTitle, string heading, string[] items, bool[] enabled, string info, Vector2 screen, bool held = false, int danger = -1, string corner = null)
        {
            menuTitle.gameObject.SetActive(showTitle);
            menuHeading.gameObject.SetActive(!showTitle && heading != null);
            menuHeading.text = heading;
            bool journey = heading == "Journey";
            menuInfoBox.gameObject.SetActive(!string.IsNullOrEmpty(info));
            menuInfo.text = info;
            foreach (var s in menuInfoCard) s.shown = journey;
            menuInfoBox.GetComponent<VerticalLayoutGroup>().padding = journey ? new RectOffset(40, 40, 18, 20) : new RectOffset(0, 0, 0, 0);
            menuInfoBox.localRotation = Quaternion.Euler(0f, 0f, journey ? -1f : 0f);
            menuControls.gameObject.SetActive(heading == "Controls");
            if (!journey) HideJourney();
            menuCorner.gameObject.SetActive(corner != null);
            bool onCorner = corner != null && menuCorner.Over(screen);
            if (corner != null)
            {
                menuCorner.Set(corner);
                menuCorner.hot = onCorner;
            }
            int hit = -1;
            for (int i = 0; i < menuItems.Count; i++)
            {
                var t = menuItems[i];
                t.gameObject.SetActive(i < items.Length);
                if (i >= items.Length) continue;
                var (label, note) = Split(items[i]);
                t.Set(label, note);
                bool on = enabled == null || enabled[i];
                t.off = !on;
                bool over = on && t.Over(screen);
                if (over) hit = i;
                t.idle = !on ? LockedBox : i == danger ? Bright : Idle;
                t.hot = over;
            }
            return onCorner ? -3 : hit;
        }

        // Journey: each car's name under it on screen (`at`, screen pixels), red cleared (2), white next (1), grey
        // ahead (0); the picked one keeps its hover; short links between neighbours. Under each name its best run
        // (`bests`), and over a car cleared within its target the stamp (`stampAt`: on screen, null for none).
        // Returns the car under the mouse.
        public int RefreshJourney(Vector2[] at, string[] names, int[] states, int picked, Vector2 screen, string[] bests, Vector2?[] stampAt)
        {
            float k = menuCanvas.scaleFactor;
            for (int i = 0; i < journeyBests.Count; i++)
            {
                journeyBests[i].gameObject.SetActive(true);
                journeyBests[i].text = bests[i];
                journeyBests[i].rectTransform.position = at[i] + Vector2.down * 24f * k;
                journeyStamps[i].gameObject.SetActive(stampAt[i].HasValue);
                if (stampAt[i].HasValue) journeyStamps[i].rectTransform.position = stampAt[i].Value;
            }
            int hit = -1;
            for (int i = 0; i < journeyNames.Count; i++)
            {
                var n = journeyNames[i];
                n.gameObject.SetActive(true);
                n.rt.position = at[i];
                n.Set(names[i]);
                n.idle = states[i] == 2 ? Blood : states[i] == 1 ? Bone : Grey;
                bool over = n.Over(screen);
                if (over) hit = i;
                n.hot = over || i == picked;
            }
            for (int i = 0; i < journeyLinks.Count; i++)
            {
                var l = journeyLinks[i];
                l.gameObject.SetActive(true);
                l.rectTransform.position = (at[i] + at[i + 1]) / 2f;
                l.color = states[i] == 2 && states[i + 1] == 2 ? Blood : Grey;
            }
            return hit;
        }

        void HideJourney()
        {
            foreach (var n in journeyNames) n.gameObject.SetActive(false);
            foreach (var l in journeyLinks) l.gameObject.SetActive(false);
            foreach (var b in journeyBests) b.gameObject.SetActive(false);
            foreach (var s in journeyStamps) s.gameObject.SetActive(false);
        }
    }
}
