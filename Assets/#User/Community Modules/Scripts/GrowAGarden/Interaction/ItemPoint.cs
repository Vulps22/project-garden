using Fusion;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Vulps22.Test.GrowAGarden.Ownership;
using Vulps22.Test.GrowAGarden.Persistence;
using Vulps22.Test.GrowAGarden.Settings;

namespace Vulps22.Test.GrowAGarden.Interaction
{
    /// <summary>What a hologram becomes once the unit it stands for has been put in.</summary>
    public enum WhenFilled
    {
        Hide,
        Solid,
        SolidWhenInstalled,
    }

    /// <summary>
    /// Where something is installed (docs/items.md → Item points). Each viewer sees their own state: a hologram for each
    /// unit still needed, at the place it acts, with what is still needed in front; items go in by being let go of inside
    /// it, and each currency has an "Add" button. The database keeps real progress; dev parts last the session.
    /// </summary>
    public class ItemPoint : MonoBehaviour, IItemReceiver
    {
        private const int COLUMN = 20;

        // A warehouse bay's planks double with every bay: past twenty bays that is a million holograms, each instantiated with
        // its own hologram materials, and entering the warehouse hung the client. A bigger stack shares out among this many.
        private const int MAX_SHOWN = COLUMN * 3;

        [Tooltip("What this installs, by the installable table's install_id (\"key.backpack\", \"warehouse.bay\").")]
        [SerializeField] private string _installId;

        [Tooltip("Shown and open only once this install is done (\"key.backpack\" for the second bag); empty for always.")]
        [SerializeField] private string _after;

        // One hologram per index across these arrays: plain arrays, because an array of a [Serializable] class arrives
        // empty in-world (docs/runtime-spawn.md, l).
        [Tooltip("Each hologram's model, textures included.")]
        [SerializeField] private GameObject[] _models = Array.Empty<GameObject>();
        [Tooltip("The requirement each hologram stands for (\"item.hammer\").")]
        [SerializeField] private string[] _requires = Array.Empty<string>();
        [Tooltip("Where each sits or acts, from the point.")]
        [SerializeField] private Vector3[] _positions = Array.Empty<Vector3>();
        [SerializeField] private Vector3[] _rotations = Array.Empty<Vector3>();
        [Tooltip("Offset between repeats of a model for a requirement of many; zero for one.")]
        [SerializeField] private Vector3[] _stacks = Array.Empty<Vector3>();
        [Tooltip("Offset between columns of 20 repeats.")]
        [SerializeField] private Vector3[] _wraps = Array.Empty<Vector3>();
        [Tooltip("What each becomes once its unit is put in: 0 hide, 1 solid, 2 solid once installed.")]
        [SerializeField] private int[] _whenFilled = Array.Empty<int>();
        [Tooltip("Each hologram's scale; zero keeps the model's own.")]
        [SerializeField] private Vector3[] _scales = Array.Empty<Vector3>();

        [Tooltip("GrowAGarden/ItemHologram: the not-installed look.")]
        [SerializeField] private Shader _hologramShader;

        [Tooltip("Letting go of an item inside this puts it in.")]
        [SerializeField] private BoxCollider _zone;

        [Tooltip("The requirements and the progress on each.")]
        [SerializeField] private TMP_Text _label;

        [Tooltip("A disabled button copied once for each currency requirement; its text is set to \"Add <Currency>\".")]
        [SerializeField] private GrabButton _addButton;

        private static readonly Color TINT = new Color(0.45f, 0.75f, 1f, 0.4f);

        private readonly List<Unit> _units = new List<Unit>();
        private readonly Dictionary<string, int> _stackCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, long> _had = new Dictionary<string, long>();
        private Transform _shown;

        private class Unit
        {
            public string requiresId;
            public long index;
            public WhenFilled whenFilled;
            public GameObject root;
            public List<(Renderer renderer, Material[] own, Material[] hologram)> looks = new List<(Renderer, Material[], Material[])>();
        }
        private readonly Dictionary<string, GrabButton> _buttons = new Dictionary<string, GrabButton>();
        private readonly HashSet<uint> _offering = new HashSet<uint>();
        private bool _known;
        private bool _installed;

        /// <summary>The local player has just put more of a requirement in: the point, the requirement, how much it now has.</summary>
        public event Action<ItemPoint, string, long> Progressed;

        /// <summary>Any item point has just had more of a requirement put in.</summary>
        public static event Action<ItemPoint, string, long> AnyProgressed;

        /// <summary>This point's install has just been completed by the local player.</summary>
        public event Action<ItemPoint> Installed;

        /// <summary>Any item point's install has just been completed by the local player.</summary>
        public static event Action<ItemPoint> AnyInstalled;

        public string InstallId => _installId;

        /// <summary>Whether the local player has this installed, for good or for this session.</summary>
        public bool IsInstalled => InstallSession.IsInstalled(_installId);

        /// <summary>Whether the install this one comes after is done, so this one may be worked on.</summary>
        public bool IsAvailable => string.IsNullOrEmpty(_after) || InstallSession.IsInstalled(_after);

        public Vector3 ReceivePoint => _zone != null ? _zone.bounds.center : transform.position;

        private void OnValidate()
        {
            if (_zone == null) _zone = GetComponent<BoxCollider>();
        }

        private void Awake()
        {
            BuildModels();
            if (_addButton != null) _addButton.gameObject.SetActive(false);
            Logger.Info($"Awake() '{gameObject.name}' — {_installId}: {_models.Length} holograms, {_units.Count} shown, shader {(_hologramShader != null && _hologramShader.isSupported ? "ok" : "missing")}");
        }

        private void OnEnable()
        {
            ItemEntity.LocalReleased += OnReleased;
            InstallSession.Changed += Refresh;
            PersistenceBridge.LocalPlayerChanged += Refresh;
            ItemCatalog.CatalogChanged += Refresh;
            PersistenceBridge.PersistenceConnected += Refresh;
            Refresh();
        }

        private void OnDisable()
        {
            ItemEntity.LocalReleased -= OnReleased;
            InstallSession.Changed -= Refresh;
            PersistenceBridge.LocalPlayerChanged -= Refresh;
            ItemCatalog.CatalogChanged -= Refresh;
            PersistenceBridge.PersistenceConnected -= Refresh;
        }

        private void OnDestroy() => ClearModels();

        /// <summary>How many of a stacked hologram to show: the requirement's quantity, set by whoever knows it (the shed, for a bay).</summary>
        public void SetStack(string requiresId, int count)
        {
            count = Math.Max(1, count);
            if (_stackCounts.TryGetValue(requiresId, out int was) && was == count) return;
            _stackCounts[requiresId] = count;
            BuildModels();
            Refresh();
        }

        /// <summary>
        /// Sets what this point installs and one hologram per entry, for a point placed at runtime (a Plot's fence side):
        /// call it on a copy that has not woken yet, under an inactive parent.
        /// </summary>
        public void Configure(string installId, GameObject[] models, string[] requires, Vector3[] positions, Vector3[] scales, WhenFilled whenFilled)
        {
            _installId = installId;
            _models = models;
            _requires = requires;
            _positions = positions;
            _rotations = new Vector3[models.Length];
            _stacks = new Vector3[models.Length];
            _wraps = new Vector3[models.Length];
            _scales = scales;
            _whenFilled = Enumerable.Repeat((int)whenFilled, models.Length).ToArray();
        }

        /// <summary>Places every hologram's model, repeated for a stack, without colliders, and makes a hologram copy of each material.</summary>
        private void BuildModels()
        {
            ClearModels();
            _shown = new GameObject("Holograms").transform;
            _shown.SetParent(transform, false);
            var next = new Dictionary<string, int>();
            for (int h = 0; h < _models.Length; h++)
            {
                if (_models[h] == null || h >= _requires.Length) continue;
                string requiresId = _requires[h];
                Vector3 stack = At(_stacks, h), wrap = At(_wraps, h);
                int count = stack == Vector3.zero ? 1 : _stackCounts.TryGetValue(requiresId, out int n) ? n : 1;
                int shown = Math.Min(count, MAX_SHOWN);
                for (int i = 0; i < shown; i++)
                {
                    next.TryGetValue(requiresId, out int index);
                    next[requiresId] = index + 1;
                    long filledAt = count == shown ? index + 1 : ((long)(i + 1) * count + shown - 1) / shown;
                    GameObject model = Instantiate(_models[h], _shown);
                    model.transform.SetLocalPositionAndRotation(At(_positions, h) + stack * (i % COLUMN) + wrap * (i / COLUMN), Quaternion.Euler(At(_rotations, h)));
                    if (At(_scales, h) != Vector3.zero) model.transform.localScale = At(_scales, h);
                    foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    var unit = new Unit { requiresId = requiresId, index = filledAt, whenFilled = h < _whenFilled.Length ? (WhenFilled)_whenFilled[h] : WhenFilled.Hide, root = model };
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                    {
                        Material[] own = r.sharedMaterials;
                        var hologram = new Material[own.Length];
                        for (int k = 0; k < own.Length; k++) hologram[k] = Hologram(own[k]);
                        unit.looks.Add((r, own, hologram));
                    }
                    _units.Add(unit);
                }
            }
        }

        private static Vector3 At(Vector3[] values, int i) => i < values.Length ? values[i] : Vector3.zero;

        private void ClearModels()
        {
            foreach (Unit unit in _units)
                foreach ((Renderer _, Material[] _, Material[] hologram) in unit.looks)
                    foreach (Material material in hologram) if (material != null) Destroy(material);
            _units.Clear();
            if (_shown != null) Destroy(_shown.gameObject);
            _shown = null;
        }

        private Material Hologram(Material own)
        {
            if (_hologramShader == null) return own;
            var material = new Material(_hologramShader) { name = (own == null ? "Item" : own.name) + " (hologram)" };
            if (own != null)
            {
                material.mainTexture = own.mainTexture;
                if (own.HasProperty("_BaseColor")) material.SetColor("_BaseColor", own.GetColor("_BaseColor"));
                else if (own.HasProperty("_Color")) material.SetColor("_BaseColor", own.GetColor("_Color"));
            }
            material.SetColor("_Tint", TINT);
            return material;
        }

        /// <summary>Shows the local player's state, and announces an install that has just completed.</summary>
        private void Refresh()
        {
            if (this == null) return;
            bool ready = ItemCatalog.IsLoaded && PersistenceBridge.IsConnected;
            bool installed = ready && IsInstalled;
            bool available = ready && IsAvailable;
            if (_shown != null) _shown.gameObject.SetActive(available);
            foreach (Unit unit in _units)
            {
                bool filled = installed || ready && InstallSession.Has(_installId, unit.requiresId) >= unit.index;
                bool solid = unit.whenFilled == WhenFilled.Solid ? filled : unit.whenFilled == WhenFilled.SolidWhenInstalled && installed;
                if (unit.root != null) unit.root.SetActive(!(filled && unit.whenFilled == WhenFilled.Hide));
                foreach ((Renderer r, Material[] own, Material[] hologram) in unit.looks)
                    if (r != null) r.sharedMaterials = solid ? own : hologram;
            }

            IReadOnlyList<(string requiresId, long qty)> needs = ItemCatalog.RequirementsOf(_installId);
            if (_label != null)
            {
                _label.gameObject.SetActive(available && !installed && needs.Count > 0);
                _label.text = Requirements(needs);
            }
            ShowButtons(available && !installed, needs);

            if (ready) Announce(needs);
            bool completed = _known && !_installed && installed;
            if (ready) { _known = true; _installed = installed; }
            if (!completed) return;
            Logger.Info($"Refresh() '{gameObject.name}' — {_installId} installed");
            Installed?.Invoke(this);
            AnyInstalled?.Invoke(this);
        }

        /// <summary>Raises Progressed for each requirement that has more in it than last seen; the first look only records.</summary>
        private void Announce(IReadOnlyList<(string requiresId, long qty)> needs)
        {
            foreach ((string requiresId, long _) in needs)
            {
                long have = InstallSession.Has(_installId, requiresId);
                bool seen = _had.TryGetValue(requiresId, out long had);
                _had[requiresId] = have;
                if (!seen || have <= had) continue;
                Progressed?.Invoke(this, requiresId, have);
                AnyProgressed?.Invoke(this, requiresId, have);
            }
        }

        /// <summary>How much of a requirement the local player has this session.</summary>
        public long Has(string requiresId) => InstallSession.Has(_installId, requiresId);

        private string Requirements(IReadOnlyList<(string requiresId, long qty)> needs)
        {
            var text = new StringBuilder("Requirements:");
            foreach ((string requiresId, long qty) in needs)
            {
                text.Append("\n");
                if (ItemIds.ScopeOf(requiresId) == "plant") text.Append($"Plant a {ItemCatalog.DisplayNameOf(requiresId)}");
                else
                {
                    long need = InstallCost.Qty(_installId, requiresId, qty);
                    text.Append($"{ItemCatalog.DisplayNameOf(requiresId)} {Math.Min(InstallSession.Has(_installId, requiresId), need)}/{need}");
                }
            }
            return text.ToString();
        }

        /// <summary>One "Add <Currency>" button per currency this install still needs.</summary>
        private void ShowButtons(bool open, IReadOnlyList<(string requiresId, long qty)> needs)
        {
            if (_addButton == null) return;
            foreach ((string requiresId, long qty) in needs)
            {
                if (!ItemCatalog.IsCurrency(requiresId)) continue;
                if (!_buttons.TryGetValue(requiresId, out GrabButton button))
                {
                    button = Instantiate(_addButton, _addButton.transform.parent);
                    button.name = $"Add {ItemCatalog.Words(requiresId)}";
                    TMP_Text caption = button.GetComponentInChildren<TMP_Text>(true);
                    if (caption != null) caption.text = $"Add {ItemCatalog.Words(requiresId)}";
                    string currency = requiresId;
                    button.Pressed += () => AddCurrency(currency);
                    button.transform.localPosition = _addButton.transform.localPosition + Vector3.down * 0.12f * _buttons.Count;
                    _buttons[requiresId] = button;
                }
                button.gameObject.SetActive(open && InstallSession.Has(_installId, requiresId) < InstallCost.Qty(_installId, requiresId, qty));
            }
        }

        /// <summary>Puts this player's currency towards the install: practice Thatch first, for the session, then real.</summary>
        private void AddCurrency(string currencyId)
        {
            Logger.Info($"AddCurrency() '{gameObject.name}' — {currencyId} for {_installId}: has {InstallSession.Has(_installId, currencyId)} of {InstallSession.Needs(_installId, currencyId)}");
            long need = InstallSession.Needs(_installId, currencyId) - InstallSession.Has(_installId, currencyId);
            if (need <= 0) return;
            long practice = Math.Min(need, Practice());
            if (practice > 0)
            {
                PersistenceBridge.Call("spend_practice_thatch", (spent, why) =>
                {
                    if (spent) InstallSession.AddDev(_installId, currencyId, practice);
                    else Logger.Warn($"AddCurrency() '{gameObject.name}' — practice {currencyId} not spent: {why}");
                    if (need > practice) AddReal(currencyId);
                }, practice);
                return;
            }
            AddReal(currencyId);
        }

        private void AddReal(string currencyId)
        {
            PersistenceBridge.Call("install_currency", (added, why) =>
            {
                if (added) return;
                Logger.Warn($"AddReal() '{gameObject.name}' — {currencyId} not added to {_installId}: {why}");
                vNotifier.Push(why == "nothing to add" ? $"Not enough {ItemCatalog.Words(currencyId)} to add" : "Couldn't add that. Try again");
            }, _installId, currencyId, PersistenceBridge.Room);
        }

        /// <summary>The local player's practice Thatch in this room: what the room shows them, less their own.</summary>
        private static long Practice()
        {
            string me = PlayerManager.LocalPlayerId;
            foreach ((string somniumId, string _, long thatch) in PersistenceBridge.RoomPlayers)
                if (somniumId == me) return Math.Max(0, thatch - PersistenceBridge.LocalPlayer.Thatch);
            return 0;
        }

        private void OnReleased(ItemEntity item)
        {
            if (item == null || _zone == null) return;
            Vector3 at = item.transform.position;
            if ((_zone.ClosestPoint(at) - at).sqrMagnitude > 1e-6f) return;
            Offer(item);
        }

        public string VerbFor(GameObject item)
        {
            ItemEntity entity = item == null ? null : item.GetComponentInParent<ItemEntity>();
            return entity != null && Wanted(entity) ? "Add" : null;
        }

        public void Receive(GameObject item) => Offer(item == null ? null : item.GetComponentInParent<ItemEntity>());

        /// <summary>Whether this install still needs this item.</summary>
        private bool Wanted(ItemEntity item)
        {
            if (IsInstalled || !IsAvailable) return false;
            foreach ((string requiresId, long qty) in ItemCatalog.RequirementsOf(_installId))
                if (requiresId == item.Id) return InstallSession.Has(_installId, requiresId) < InstallCost.Qty(_installId, requiresId, qty);
            return false;
        }

        /// <summary>Puts an item in: a dev item for the session, a real one through the database. One not needed stays where it fell.</summary>
        private void Offer(ItemEntity item)
        {
            if (item == null || !ItemCatalog.RequirementsOf(_installId).Any(n => n.requiresId == item.Id)) return;
            string name = ItemCatalog.DisplayNameOf(item.Id);
            if (!Wanted(item)) { vNotifier.Push($"{name} isn't needed here"); return; }
            uint id = item.NetworkId;
            if (id == 0 || !_offering.Add(id)) return;
            if (item.IsDev)
            {
                InstallSession.AddDev(_installId, item.Id, 1);
                StartCoroutine(Remove(item, id));
                return;
            }
            PersistenceBridge.Call("install_item", (added, why) =>
            {
                if (added) { if (item != null) StartCoroutine(Remove(item, id)); else _offering.Remove(id); return; }
                _offering.Remove(id);
                Logger.Warn($"Offer() '{gameObject.name}' — '{item?.Id}' not added to {_installId}: {why}");
                vNotifier.Push(why == "full" || why == "installed" ? $"{name} isn't needed here" : "Couldn't add that. Try again");
            }, _installId, item.Id, id);
        }

        /// <summary>The item leaves every hand and the world. Its authority is taken first: despawning needs it.</summary>
        private IEnumerator Remove(ItemEntity item, uint id)
        {
            if (item.TryGetComponent(out XRGrabInteractable grab) && grab.isSelected && grab.interactionManager != null)
                grab.interactionManager.CancelInteractableSelection((UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)grab);
            foreach (Renderer r in item.GetComponentsInChildren<Renderer>(true)) if (r != null) r.enabled = false;
            foreach (Collider c in item.GetComponentsInChildren<Collider>(true)) if (c != null) c.enabled = false;

            NetworkObject obj = item.GetComponent<NetworkObject>();
            bool granted = false;
            yield return WorldBridge.TakeAuthority(obj, r => granted = r);
            if (granted) WorldBridge.Despawn(obj, $"Remove() '{gameObject.name}' installed item {id}");
            else Logger.Warn($"Remove() '{gameObject.name}' — no authority over installed item {id}; it stays hidden here only");
            _offering.Remove(id);
        }
    }
}
