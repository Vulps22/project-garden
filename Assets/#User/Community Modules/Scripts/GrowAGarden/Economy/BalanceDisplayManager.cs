using TMPro;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Economy
{
    /// <summary>
    /// A scoreboard. The economy sends the top ten on one board's bridge (the capital's), and every board in every town
    /// shows what arrives (docs/towns.md).
    /// </summary>
    public class BalanceDisplayManager : MonoBehaviour
    {
        private const byte MESSAGE_ID = 0;

        // One message, every board: each town's scoreboard shows the same top ten.
        private static event System.Action<string[], int[]> Shown;

        [SerializeField] private NetworkMessenger _bridge;
        [SerializeField] private GameObject[] _displays;

        private TMP_Text[] _nameTexts;
        private TMP_Text[] _balanceTexts;

        private void Start()
        {
            _bridge.MessageToAll += OnMessageToAll;
            Shown += _Set;

            _nameTexts = new TMP_Text[_displays.Length];
            _balanceTexts = new TMP_Text[_displays.Length];
            for (int i = 0; i < _displays.Length; i++)
            {
                _nameTexts[i] = _displays[i].transform.Find("NameText")?.GetComponent<TMP_Text>();
                _balanceTexts[i] = _displays[i].transform.Find("BalanceText")?.GetComponent<TMP_Text>();
                if (_nameTexts[i] == null || _balanceTexts[i] == null)
                    Logger.Warn($"Start() '{gameObject.name}' — display {i} has no NameText or BalanceText; it will stay blank");
            }
        }

        private void OnDestroy()
        {
            _bridge.MessageToAll -= OnMessageToAll;
            Shown -= _Set;
        }

        /// <summary>
        /// Called by EconomyManager on master client with the sorted top-10 list.
        /// Serialises and broadcasts to all clients including master.
        /// </summary>
        public void Set(string[] names, int[] balances)
        {
            if (!PlayerManager.IsMaster) return;

            int count = Mathf.Min(names.Length, balances.Length, _displays.Length);

            int size = BytesWriter.ByteSize; // entry count byte
            for (int i = 0; i < count; i++)
                size += sizeof(short) + System.Text.Encoding.UTF8.GetByteCount(names[i])
                      + BytesWriter.IntSize;


            var writer = new BytesWriter(size);
            writer.AddByte((byte)count);
            for (int i = 0; i < count; i++)
            {
                writer.AddAutoString(names[i]);
                writer.AddInt(balances[i]);
            }

            _bridge.SendToAll(MESSAGE_ID, writer.Data);
        }

        private void OnMessageToAll(byte id, byte[] data)
        {
            if (id != MESSAGE_ID) return;

            var reader = new BytesReader(data);
            int count = reader.NextByte();

            var names = new string[count];
            var balances = new int[count];
            for (int i = 0; i < count; i++)
            {
                names[i] = reader.NextAutoString();
                balances[i] = reader.NextInt();
            }

            Shown?.Invoke(names, balances);
        }

        private void _Set(string[] names, int[] balances)
        {
            for (int i = 0; i < _displays.Length; i++)
            {
                bool active = i < names.Length;
                _displays[i].SetActive(active);
                if (active)
                {
                    _nameTexts[i].text = names[i];
                    _balanceTexts[i].text = balances[i].ToString();
                }
                else
                {
                }
            }
        }
    }
}
