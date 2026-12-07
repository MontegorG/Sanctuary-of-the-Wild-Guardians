using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Sanctuary.Game
{
    /// <summary>
    /// The in-game screens, opened from the main menu's Continue button:
    /// Sanctuary (buildings), Clinic (animals), Missions (Daily Solo Missions) and Guardian (gear).
    /// Everything is built from code and driven by the server; timers count down locally between
    /// refreshes, and the screen re-fetches when one finishes.
    /// </summary>
    public class SanctuaryHud : MonoBehaviour
    {
        private enum Tab { Sanctuary, Clinic, Missions, Guardian }

        private const float RefreshEverySeconds = 30f;

        private AuthManager _auth;
        private Action _onClose;
        private GameApi _api;
        private SanctuaryTheme _theme;

        private Tab _tab = Tab.Sanctuary;
        private SanctuaryState _state;
        private MissionBoard _board;
        private float _stateAt;
        private float _boardAt;
        private bool _busy;
        private float _nextRefresh;
        private bool _refreshQueued;
        private float _lastRefreshAt;

        private CanvasGroup _group;
        private TMP_Text _resources;
        private TMP_Text _heading;
        private TMP_Text _summary;
        private TMP_Text _toast;
        private RectTransform _list;
        private RectTransform _popupLayer;
        private readonly Dictionary<Tab, Button> _tabButtons = new Dictionary<Tab, Button>();
        private readonly List<(TMP_Text Text, float EndsAt, string Format)> _timers = new List<(TMP_Text, float, string)>();
        private Coroutine _toastFade;

        public static SanctuaryHud Open(AuthManager auth, Action onClose)
        {
            var root = Ui.Overlay("Sanctuary HUD", 50);
            var hud = root.gameObject.AddComponent<SanctuaryHud>();
            hud._auth = auth;
            hud._onClose = onClose;
            hud.Build(root);
            return hud;
        }

        private void Build(RectTransform root)
        {
            _theme = SanctuaryTheme.Load();
            _api = new GameApi(() => _auth != null ? _auth.SessionToken : null);
            _api.SessionExpired += Close;
            _group = gameObject.AddComponent<CanvasGroup>();

            Ui.Stretch(Ui.Image(root, "Background", null, _theme.background).rectTransform);

            // Top bar: title, resources, back.
            var top = Ui.TopStrip(Ui.Rect(root, "Top Bar"), 20, 70, 40, 40);
            Ui.HorizontalBar(top, 30, TextAnchor.MiddleLeft);
            var title = Ui.Text(top, "Sanctuary of the Wild Guardians", _theme.titleFont, 40, _theme.heading);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.gameObject.AddComponent<LayoutElement>().preferredWidth = 640;
            _resources = Ui.Text(top, "", _theme.bodyFont, 24, _theme.heading, TextAlignmentOptions.Right);
            _resources.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            Ui.Button(top, "Menu", _theme.button, _theme.accent, _theme.titleFont, 150, 56, Close, _theme.rowText);

            // Tabs.
            var tabs = Ui.TopStrip(Ui.Rect(root, "Tabs"), 105, 64, 40, 40);
            Ui.HorizontalBar(tabs, 16, TextAnchor.MiddleCenter);
            foreach (Tab tab in Enum.GetValues(typeof(Tab)))
            {
                var t = tab;
                _tabButtons[tab] = Ui.Button(tabs, tab.ToString(), _theme.button, _theme.accent, _theme.titleFont, 220, 60, () => SwitchTab(t));
            }

            // Main window (wood board): heading on the top plank, summary line, scrolling list.
            var window = Ui.Image(root, "Window", _theme.window, new Color(0.45f, 0.25f, 0.18f));
            Ui.Stretch(window.rectTransform, 80, 80, 185, 90);
            _heading = Ui.Text(window.transform, "", _theme.titleFont, 40, _theme.heading, TextAlignmentOptions.Center);
            Ui.TopStrip(_heading.rectTransform, 12, 70, 200, 200);
            _summary = Ui.Text(window.transform, "", _theme.bodyFont, 24, _theme.heading, TextAlignmentOptions.Center);
            Ui.TopStrip(_summary.rectTransform, 105, 40, 60, 60);
            var listArea = Ui.Rect(window.transform, "List");
            Ui.Stretch(listArea, 50, 50, 155, 40);
            _list = Ui.ScrollList(listArea, 12);

            // Toast line for errors and rewards.
            _toast = Ui.Text(root, "", _theme.bodyFont, 26, _theme.heading, TextAlignmentOptions.Center);
            var toastRect = _toast.rectTransform;
            toastRect.anchorMin = new Vector2(0, 0);
            toastRect.anchorMax = new Vector2(1, 0);
            toastRect.pivot = new Vector2(0.5f, 0);
            toastRect.offsetMin = new Vector2(80, 25);
            toastRect.offsetMax = new Vector2(-80, 75);

            _popupLayer = Ui.Rect(root, "Popups");
            Ui.Stretch(_popupLayer);

            SwitchTab(Tab.Sanctuary);
        }

        private void Close()
        {
            if (this == null) return;
            _api.SessionExpired -= Close;
            var callback = _onClose;
            Destroy(gameObject);
            callback?.Invoke();
        }

        // ---------- refresh and timers ----------

        private void Update()
        {
            var now = Time.realtimeSinceStartup;
            var anyFinished = false;
            for (var i = 0; i < _timers.Count; i++)
            {
                var (text, endsAt, format) = _timers[i];
                var left = Mathf.CeilToInt(endsAt - now);
                if (left <= 0) anyFinished = true;
                if (text != null) text.text = string.Format(format, Ui.Duration(Mathf.Max(0, left)));
            }

            // Re-fetch when a timer runs out (at most every few seconds, in case the server
            // clock is slightly behind), and every so often anyway.
            var timerDue = anyFinished && !_refreshQueued && now - _lastRefreshAt > 3f;
            if ((timerDue || now >= _nextRefresh) && !_busy)
            {
                _refreshQueued = true;
                _lastRefreshAt = now;
                _nextRefresh = now + RefreshEverySeconds;
                StartCoroutine(Refresh(quiet: true));
            }
        }

        private void SwitchTab(Tab tab)
        {
            _tab = tab;
            foreach (var pair in _tabButtons)
            {
                var image = pair.Value.GetComponent<Image>();
                var sprite = pair.Key == tab ? _theme.buttonGo : _theme.button;
                if (sprite != null) image.sprite = sprite;
                else image.color = pair.Key == tab ? _theme.accent : _theme.accent * 0.7f;
                Ui.SetLabelColor(pair.Value, pair.Key == tab ? Color.white : _theme.rowText);
            }
            Render();
            if (Application.isPlaying) StartCoroutine(Refresh(quiet: false));
        }

        /// <summary>Editor previews and tests: show given data on a tab without calling the server.</summary>
        public void ShowData(SanctuaryState state, MissionBoard board, int tab)
        {
            _state = state;
            _board = board;
            _stateAt = _boardAt = Time.realtimeSinceStartup;
            SwitchTab((Tab)tab);
            foreach (var (text, endsAt, format) in _timers)
            {
                if (text != null) text.text = string.Format(format, Ui.Duration(Mathf.CeilToInt(endsAt - Time.realtimeSinceStartup)));
            }
        }

        private IEnumerator Refresh(bool quiet)
        {
            string error = null;
            yield return _api.GetSanctuary(s => { _state = s; _stateAt = Time.realtimeSinceStartup; }, e => error = e);
            if (error == null && _tab == Tab.Missions)
            {
                yield return _api.GetMissions(b => { _board = b; _boardAt = Time.realtimeSinceStartup; }, e => error = e);
            }
            _refreshQueued = false;
            if (error != null && !quiet) ShowToast(error, true);
            Render();
        }

        /// <summary>Runs one action with the screen locked, then shows its result.</summary>
        private void Act(Func<Action<string>, IEnumerator> call)
        {
            if (_busy) return;
            StartCoroutine(ActRoutine(call));
        }

        private IEnumerator ActRoutine(Func<Action<string>, IEnumerator> call)
        {
            _busy = true;
            _group.interactable = false;
            string error = null;
            yield return call(e => error = e);
            _busy = false;
            _group.interactable = true;
            if (error != null) ShowToast(error, true);
            Render();
        }

        private void Apply(SanctuaryState state)
        {
            _state = state;
            _stateAt = Time.realtimeSinceStartup;
        }

        private void Apply(MissionBoard board)
        {
            _board = board;
            _boardAt = Time.realtimeSinceStartup;
        }

        // ---------- rendering ----------

        private void Render()
        {
            if (_list == null) return;
            _timers.Clear();
            Ui.Clear(_list);
            RenderResources();

            if (_state == null)
            {
                _heading.text = _tab.ToString();
                _summary.text = "Loading...";
                return;
            }

            switch (_tab)
            {
                case Tab.Sanctuary: RenderBuildings(); break;
                case Tab.Clinic: RenderClinic(); break;
                case Tab.Missions: RenderMissions(); break;
                case Tab.Guardian: RenderGuardian(); break;
            }
        }

        private void RenderResources()
        {
            if (_state?.resources == null)
            {
                _resources.text = "";
                return;
            }
            var r = _state.resources;
            var cap = _state.storageCap;
            _resources.text =
                $"Supplies {r.supplies}/{cap}    Food {r.food}/{cap}    Medicine {r.medicine}/{cap}    " +
                $"Coins {r.coins}    Gear parts {r.gearParts}    Power {_state.guardian?.power ?? 0}";
        }

        private TMP_Text Line(Transform parent, string text, float size, bool bold = false)
        {
            // Popup headings use the decorative title font; everything in a row uses the easy-to-read
            // body font, with row titles (26+) in bold.
            var heading = size >= 34;
            var t = Ui.Text(parent, text, heading ? _theme.titleFont : _theme.bodyFont, heading ? size : Mathf.Min(size, 28), _theme.rowText);
            if (bold || (!heading && size >= 26)) t.fontStyle = FontStyles.Bold;
            return t;
        }

        private TMP_Text TimerLine(Transform parent, int secondsLeft, float fetchedAt, string format)
        {
            var text = Line(parent, "", 22);
            text.color = _theme.accent;
            text.fontStyle = FontStyles.Bold;
            _timers.Add((text, fetchedAt + secondsLeft, format));
            return text;
        }

        private Button AddButton(Transform parent, string label, bool primary, Action onClick, float width = 190)
        {
            return Ui.Button(parent, label, primary ? _theme.buttonGo : _theme.button, primary ? _theme.accent : Color.gray,
                _theme.titleFont, width, 56, () => onClick(), primary ? Color.white : _theme.rowText);
        }

        private Button DisabledButton(Transform parent, string label, float width = 190)
        {
            var b = Ui.Button(parent, label, _theme.buttonDisabled, Color.gray, _theme.titleFont, width, 56, null);
            b.interactable = false;
            return b;
        }

        private void Empty(string message)
        {
            var (info, _) = Ui.Row(_list, _theme.row);
            Line(info, message, 24).alignment = TextAlignmentOptions.Center;
        }

        // Sanctuary tab: buildings and upgrades.
        private void RenderBuildings()
        {
            _heading.text = "Sanctuary";
            _summary.text = $"Headquarters level {_state.headquartersLevel}    Mission slots {_state.missionSlots}    " +
                            $"Clinic pens {_state.clinicPens}    Storage {_state.storageCap} each";

            foreach (var b in _state.buildings)
            {
                var (info, actions) = Ui.Row(_list, _theme.row);
                Line(info, $"{b.name}   Level {b.level}/{b.maxLevel}", 30);
                Line(info, b.description, 20);

                if (b.upgrading)
                {
                    TimerLine(info, b.upgradeSecondsRemaining, _stateAt, $"Upgrading to level {b.level + 1}: {{0}} left");
                    DisabledButton(actions, "Upgrading");
                    continue;
                }
                if (!b.hasNext)
                {
                    Line(info, "Fully upgraded.", 20, true);
                    continue;
                }

                var next = b.next;
                var needsHq = next.requiresHeadquarters > _state.headquartersLevel;
                Line(info, $"Next level costs {Ui.Amounts(next.cost, "nothing")} and takes {Ui.Duration(next.durationSeconds)}." +
                           (needsHq ? $"  Needs Headquarters level {next.requiresHeadquarters}." : ""), 20, true);
                if (needsHq)
                {
                    DisabledButton(actions, $"Needs HQ {next.requiresHeadquarters}");
                }
                else
                {
                    var id = b.id;
                    AddButton(actions, "Upgrade", true, () => Act(fail => _api.UpgradeBuilding(id,
                        r => { Apply(r.sanctuary); ShowToast($"{b.name} upgrade started."); }, fail)));
                }
            }
        }

        // Clinic tab: waiting animals, pens, and the Companion Grove.
        private void RenderClinic()
        {
            var companions = _state.animals.Count(a => a.status == "companion");
            _heading.text = "Clinic";
            _summary.text = $"Pens in use {_state.pensInUse}/{_state.clinicPens}    Companion Grove {companions}/{_state.companionSlots}";

            DevClinicTools();

            if (_state.animals.Count == 0)
            {
                Empty("No animals right now. Rescue missions bring new arrivals here.");
                return;
            }

            foreach (var a in _state.animals.OrderBy(StatusOrder))
            {
                var (info, actions) = Ui.Row(_list, _theme.row);
                Line(info, $"{a.name} the {a.speciesName}   ({Ui.Title(a.rarity)})", 30);
                var id = a.id;

                switch (a.status)
                {
                    case "waiting":
                        Line(info, $"Waiting for a pen. Care costs {Ui.Amounts(a.careCost)}.", 20);
                        if (_state.pensInUse >= _state.clinicPens) DisabledButton(actions, "Pens full");
                        else AddButton(actions, "Admit", true, () => Act(fail => _api.Admit(id,
                            r => { Apply(r.sanctuary); ShowToast($"{a.name} is settling into a pen."); }, fail)));
                        break;

                    case "inclinic" when !a.healed:
                        TimerLine(info, a.secondsUntilHealed, _stateAt, "Recovering: {0} left");
                        DisabledButton(actions, "Healing");
                        break;

                    case "inclinic":
                        Line(info, $"Healed! Releasing pays {Ui.Amounts(a.releaseReward)}.", 20, true);
                        AddButton(actions, "Release", true, () => Release(a));
                        if (companions < _state.companionSlots)
                        {
                            AddButton(actions, "Keep", false, () => Act(fail => _api.Keep(id, null,
                                r => { Apply(r.sanctuary); ShowToast($"{a.name} moved into the Companion Grove."); }, fail)));
                        }
                        else
                        {
                            AddButton(actions, "Swap in", false, () => ShowSwapPicker(a));
                        }
                        break;

                    case "companion":
                        Line(info, $"Lives in your Companion Grove. Releasing pays {Ui.Amounts(a.releaseReward)}.", 20);
                        AddButton(actions, "Release", false, () => Release(a));
                        break;
                }
            }
        }

        private static int StatusOrder(Animal a) =>
            a.status == "inclinic" && a.healed ? 0 : a.status == "waiting" ? 1 : a.status == "inclinic" ? 2 : 3;

        private void Release(Animal a)
        {
            Act(fail => _api.Release(a.id, r =>
            {
                Apply(r.sanctuary);
                ShowToast($"{a.name} returned to the wild. You received {Ui.Amounts(r.reward)}.");
            }, fail));
        }

        private void ShowSwapPicker(Animal incoming)
        {
            var popup = Popup($"Keep {incoming.name}?");
            Line(popup, $"The Companion Grove is full. Choose a companion to release in exchange (they still pay their release reward).", 22);
            foreach (var c in _state.animals.Where(x => x.status == "companion"))
            {
                var (info, actions) = Ui.Row(popup, _theme.row * 0.95f);
                Line(info, $"{c.name} the {c.speciesName}", 26);
                Line(info, $"Release pays {Ui.Amounts(c.releaseReward)}.", 20);
                var swapId = c.id;
                AddButton(actions, "Release", true, () =>
                {
                    ClosePopups();
                    Act(fail => _api.Keep(incoming.id, swapId, r =>
                    {
                        Apply(r.sanctuary);
                        ShowToast($"{incoming.name} joined the grove and {c.name} returned to the wild. You received {Ui.Amounts(r.reward)}.");
                    }, fail));
                });
            }
            var buttons = Ui.Rect(popup, "Buttons");
            Ui.HorizontalBar(buttons, 16, TextAnchor.MiddleCenter);
            AddButton(buttons, "Cancel", false, ClosePopups);
        }

        // Missions tab: Daily Solo Missions.
        private void RenderMissions()
        {
            _heading.text = "Daily Solo Missions";
            if (_board == null)
            {
                _summary.text = "Loading...";
                return;
            }

            _summary.text = $"Used {_board.dailiesUsed}/{_board.dailiesPerDay} today    New missions in {Ui.Duration(_board.secondsUntilReset)}    Guardian power {_board.guardianPower}" +
                            (_board.guardianBusy ? "    Your guardian is out on a mission" : "");
            _timers.Add((null, _boardAt + _board.secondsUntilReset, null)); // re-fetch when the day rolls over

            foreach (var d in _board.dailies)
            {
                var m = d.mission;
                var (info, actions) = Ui.Row(_list, _theme.row);
                Line(info, $"{m.name}   ({Ui.Title(m.type)}, {Ui.Duration(m.durationSeconds)})", 30);
                Line(info, m.description, 20);
                Line(info, "Sanctuary gets: " + Ranges(m.ownerRewards) + (m.hasAnimals ? "; " + RescueOdds(m.animals) : ""), 20);
                Line(info, "Guardian gets: " + Ranges(m.runnerRewards) +
                           (m.hasGear ? $"; {m.gear.chancePercent}% chance of gear ({OrList(m.gear.names)})" : ""), 20);
                var power = Line(info, $"Recommended power {m.recommendedPower}. You'll earn {d.powerPercent}% of the rewards.", 20, true);
                if (d.powerPercent < 100) power.color = _theme.warning;

                switch (d.status)
                {
                    case "available":
                        if (_board.guardianBusy || _board.dailiesUsed >= _board.dailiesPerDay) DisabledButton(actions, "Start");
                        else
                        {
                            var id = m.id;
                            AddButton(actions, "Start", true, () => Act(fail => _api.StartDaily(id, r =>
                            {
                                Apply(r.board);
                                ShowToast($"Your guardian set out: {m.name}.");
                            }, fail)));
                        }
                        break;
                    case "running":
                        TimerLine(info, d.secondsRemaining, _boardAt, "On the mission: {0} left");
                        DisabledButton(actions, "Running");
                        break;
                    case "ready":
                        var runId = d.runId;
                        AddButton(actions, "Claim", true, () => Act(fail => _api.Claim(runId, r =>
                        {
                            Apply(r.board);
                            ShowClaim(m, r);
                            StartCoroutine(Refresh(quiet: true)); // pick up new animals and gear
                        }, fail)));
                        break;
                    default:
                        DisabledButton(actions, "Done");
                        break;
                }
            }
        }

        private static string RescueOdds(DropChance animals) =>
            animals.rolls <= 1
                ? $"{animals.chancePercent}% chance to rescue a {OrList(animals.names)}"
                : $"{animals.rolls} rescue chances at {animals.chancePercent}% each ({OrList(animals.names)})";

        private static string OrList(List<string> names) =>
            names.Count <= 1 ? string.Join("", names) : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[names.Count - 1];

        private static string Ranges(List<RewardRange> ranges) =>
            ranges.Count == 0 ? "nothing" : string.Join(", ", ranges.Select(r =>
                r.min == r.max ? $"{r.min} {Ui.ResourceName(r.resource)}" : $"{r.min}-{r.max} {Ui.ResourceName(r.resource)}"));

        private void ShowClaim(MissionInfo m, ClaimResponse r)
        {
            var popup = Popup($"{m.name} complete!");
            Line(popup, "For your sanctuary: " + Ui.Amounts(r.ownerRewards), 24);
            Line(popup, "For your guardian: " + Ui.Amounts(r.runnerRewards), 24);
            foreach (var a in r.animals) Line(popup, $"Rescued {a.name} the {a.speciesName}! They're waiting at the clinic.", 24, true);
            foreach (var g in r.gear) Line(popup, $"Found gear: {g.name} ({Ui.Title(g.rarity)})", 24, true);
            if (r.lostToFullStorage != null && !r.lostToFullStorage.IsEmpty)
            {
                var lost = Line(popup, $"Storehouse full, so {Ui.Amounts(r.lostToFullStorage)} was left behind.", 22);
                lost.color = _theme.warning;
            }
            var buttons = Ui.Rect(popup, "Buttons");
            Ui.HorizontalBar(buttons, 16, TextAnchor.MiddleCenter);
            AddButton(buttons, "Great!", true, ClosePopups);
        }

        // Guardian tab: power, gear by slot.
        private void RenderGuardian()
        {
            var g = _state.guardian;
            _heading.text = "Guardian";
            _summary.text = $"Power {g?.power ?? 0}    Equip one item per slot. Upgrades use gear parts and coins.";

            DevGearTools();
            if (g == null || g.items.Count == 0)
            {
                Empty("No gear yet.");
                return;
            }

            var slots = new[] { "head", "body", "hands", "feet", "tool" };
            foreach (var item in g.items.OrderBy(i => Array.IndexOf(slots, i.slot)).ThenByDescending(i => i.equipped).ThenByDescending(i => i.power))
            {
                var (info, actions) = Ui.Row(_list, item.equipped ? _theme.row : _theme.row * 0.9f);
                Line(info, $"{item.name}   ({Ui.Title(item.rarity)} {item.slot})", 30);
                Line(info, $"Level {item.level}/{item.maxLevel}    Power {item.power}" + (item.equipped ? "    Equipped" : ""), 20, item.equipped);
                if (item.canUpgrade) Line(info, $"Upgrade to power {item.nextPower} for {Ui.Amounts(item.upgradeCost)}.", 20);

                var id = item.id;
                if (!item.equipped)
                {
                    AddButton(actions, "Equip", false, () => Act(fail => _api.Equip(id,
                        r => { Apply(r.sanctuary); ShowToast($"Equipped {item.name}."); }, fail)));
                }
                if (item.canUpgrade)
                {
                    AddButton(actions, "Upgrade", true, () => Act(fail => _api.UpgradeGear(id,
                        r => { Apply(r.sanctuary); ShowToast($"{item.name} is now level {item.level + 1}."); }, fail)));
                }
                else
                {
                    DisabledButton(actions, "Max level");
                }
            }
        }

        // ---------- development tools ----------

        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void DevClinicTools()
        {
            var (info, actions) = Ui.Row(_list, new Color(0.8f, 0.8f, 0.9f));
            Line(info, "Developer tools (only in the Editor): add a rescued animal.", 20);
            foreach (var species in new[] { "fox", "owl", "badger" })
            {
                var s = species;
                AddButton(actions, "+ " + Ui.Title(s), false, () => Act(fail => _api.DevRescue(s, Apply, fail)), 140);
            }
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void DevGearTools()
        {
            var (info, actions) = Ui.Row(_list, new Color(0.8f, 0.8f, 0.9f));
            Line(info, "Developer tools (only in the Editor): add gear.", 20);
            foreach (var gear in new[] { "scout-hood", "rescue-net", "warden-helm" })
            {
                var id = gear;
                AddButton(actions, "+ " + id, false, () => Act(fail => _api.DevGear(id, Apply, fail)), 170);
            }
        }

        // ---------- popups and toast ----------

        private RectTransform Popup(string title)
        {
            ClosePopups();
            var shade = Ui.Image(_popupLayer, "Shade", null, new Color(0, 0, 0, 0.6f));
            shade.raycastTarget = true; // block clicks behind the popup
            Ui.Stretch(shade.rectTransform);

            var panel = Ui.Image(shade.transform, "Popup", null, _theme.row);
            var rt = panel.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(40, 40, 30, 30);
            layout.spacing = 14;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            rt.sizeDelta = new Vector2(1000, 0);

            var heading = Line(rt, title, 36);
            heading.alignment = TextAlignmentOptions.Center;
            return rt;
        }

        private void ClosePopups() => Ui.Clear(_popupLayer);

        private void ShowToast(string message, bool isError = false)
        {
            if (_toastFade != null) StopCoroutine(_toastFade);
            _toast.text = message;
            _toast.color = isError ? new Color(1f, 0.75f, 0.7f) : _theme.heading;
            _toast.alpha = 1f;
            _toastFade = StartCoroutine(FadeToast());
        }

        private IEnumerator FadeToast()
        {
            yield return new WaitForSecondsRealtime(5f);
            for (var t = 0f; t < 1f; t += Time.unscaledDeltaTime)
            {
                _toast.alpha = 1f - t;
                yield return null;
            }
            _toast.text = "";
            _toastFade = null;
        }
    }
}
