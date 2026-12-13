using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Vulps22.Test.GrowAGarden.Persistence;

namespace Vulps22.Test.GrowAGarden.DevTools
{
    /// <summary>
    /// The owner's Keys panel (docs/persistence.md → Storage): everyone in the room by name; a name opens their page, where
    /// each key is granted or revoked and their warehouse bays set. The database refuses anyone but Vulps.
    /// </summary>
    public partial class MarketApp
    {
        private const string DEV_ROOM_PLAYERS = "dev_room_players";

        /// <summary>Every key there is. A key is just its name in the keys table.</summary>
        private static readonly string[] KEYS = { "key.warehouse", "key.backpack", "key.backpack.2", "key.backpack.3", "key.fence_1_wood", "key.fence_2_wood", "key.fence_3_wood" };

        private RectTransform _keys;
        private RectTransform _keysList;
        private TMP_Text _keysTitle;
        private Button _keysBack;
        private string _keysPlayer;        // whose page is open, or null for the list
        private bool _keysDirty;
        private bool _keysSubscribed;

        private void BuildKeys()
        {
            Image bg = Panel("KeysPanel", _page, PANEL);
            _keys = bg.rectTransform;
            Stretch(_keys, 0, 0, 0, 0);

            Button done = MakeButton("Done", _keys, "‹ Done", 28, KEY);
            Place(done.transform, 20, -14, 130, 60);
            done.onClick.AddListener(() => ShowKeys(false));

            _keysBack = MakeButton("Players", _keys, "‹ Players", 26, KEY);
            Place(_keysBack.transform, 810, -14, 130, 60);
            _keysBack.onClick.AddListener(() => { _keysPlayer = null; FillKeys(); });

            _keysTitle = Text("Title", _keys, "Keys", 40, ACCENT, TextAlignmentOptions.Center);
            Place(_keysTitle.transform, 160, -14, 640, 60);

            var list = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup));
            _keysList = (RectTransform)list.transform;
            _keysList.SetParent(_keys, false);
            Stretch(_keysList, 60, 110, 60, 20);
            var layout = list.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 10;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.UpperCenter;

            _keys.gameObject.SetActive(false);
        }

        private void OpenKeys()
        {
            if (!_keysSubscribed)
            {
                PersistenceBridge.Subscribe($"SELECT * FROM {DEV_ROOM_PLAYERS}");
                _keysSubscribed = true;
            }
            _keysPlayer = null;
            ShowKeys(true);
        }

        private void ShowKeys(bool show)
        {
            if (_keys == null) return;
            _market.gameObject.SetActive(!show);
            _keys.gameObject.SetActive(show);
            if (show) FillKeys();
        }

        private void OnKeysTableChanged(string table)
        {
            if (table == DEV_ROOM_PLAYERS && _keys != null && _keys.gameObject.activeSelf) _keysDirty = true;
        }

        /// <summary>The room's players, or the open player's page.</summary>
        private void FillKeys()
        {
            _keysDirty = false;
            if (_keysList == null) return;
            for (int i = _keysList.childCount - 1; i >= 0; i--) Destroy(_keysList.GetChild(i).gameObject);

            var players = new List<JArray>(PersistenceBridge.Rows(DEV_ROOM_PLAYERS));
            players.Sort((a, b) => string.Compare((string)a[1], (string)b[1], System.StringComparison.OrdinalIgnoreCase));
            JArray open = _keysPlayer == null ? null : players.Find(row => (string)row[0] == _keysPlayer);
            _keysBack.gameObject.SetActive(open != null);

            if (open == null)
            {
                _keysPlayer = null;
                _keysTitle.text = "Keys";
                if (players.Count == 0) Row("Nobody here yet, or the database has not answered", CELL, null);
                foreach (JArray player in players)
                {
                    string id = (string)player[0];
                    Row((string)player[1], CELL, () => { _keysPlayer = id; FillKeys(); });
                }
                return;
            }

            string somniumId = (string)open[0];
            _keysTitle.text = (string)open[1];
            var held = new HashSet<string>();
            if (open[3] is JArray keys) foreach (JToken key in keys) held.Add((string)key);
            foreach (string key in KEYS)
            {
                bool has = held.Contains(key);
                Row(has ? $"{key}  · granted, tap to revoke" : $"{key}  · tap to grant", has ? CELL_LIT : CELL,
                    () => Ask(has ? "revoke_key" : "grant_key", somniumId, key));
            }

            int bays = (int)(uint)open[2];
            var line = new GameObject("Bays", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            var lineRect = (RectTransform)line.transform;
            lineRect.SetParent(_keysList, false);
            lineRect.sizeDelta = new Vector2(0, 70);
            var across = line.GetComponent<HorizontalLayoutGroup>();
            across.spacing = 10;
            across.childControlWidth = true;
            across.childForceExpandWidth = true;
            Button less = MakeButton("Less", lineRect, "−", 34, KEY);
            Text("Count", lineRect, $"{bays} bays", 30, Color.white, TextAlignmentOptions.Center);
            Button more = MakeButton("More", lineRect, "+", 34, KEY);
            less.interactable = bays > 0;
            less.onClick.AddListener(() => Ask("set_bays", somniumId, (uint)(bays - 1)));
            more.onClick.AddListener(() => Ask("set_bays", somniumId, (uint)(bays + 1)));
        }

        private void Row(string label, Color colour, UnityEngine.Events.UnityAction tapped)
        {
            Button row = MakeButton(label, _keysList, label, 30, colour);
            ((RectTransform)row.transform).sizeDelta = new Vector2(0, 70);
            if (tapped == null) row.interactable = false;
            else row.onClick.AddListener(tapped);
        }

        private static void Ask(string reducer, params object[] args)
        {
            PersistenceBridge.Call(reducer, (done, why) =>
            {
                if (done) return;
                Logger.Warn($"Ask() 'MarketApp' — {reducer} refused: {why}");
                vNotifier.Push($"Couldn't change that: {why}");
            }, args);
        }
    }
}
