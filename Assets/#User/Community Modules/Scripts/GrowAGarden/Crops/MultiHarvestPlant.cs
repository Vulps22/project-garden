using UnityEngine;
using Vulps22.Test.GrowAGarden.Ownership;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// Bears again after each harvest, for a season: a tomato, an eggplant. Each socket fruits its
    /// plant's HarvestCount times, then the plant withers and frees its slot, which is the ending
    /// #43 was missing. A potato is one with no pause and its fruit born ripe: twenty dug one after
    /// another. A berry bush is one that bears forever.
    /// </summary>
    public class MultiHarvestPlant : BearingPlant
    {
        [Tooltip("Seconds before an emptied socket bears again. Zero makes the plant a vending " +
                 "machine, which reads badly for most crops; a potato wants exactly that.")]
        [SerializeField] private float _regrowDelay = 30f;

        [Tooltip("What it bears is ripe at once: the next potato is there to pull the moment the last one is.")]
        [SerializeField] private bool _bearsRipe;

        [Tooltip("Never spent and never withers: a berry bush holds its slot until its Garden is cleared.")]
        [SerializeField] private bool _forever;

        protected override bool BearsRipe => _bearsRipe;
        protected override bool BearsForever => _forever;

        private float _bearAgainAt = -1f;

        /// <summary>A season, not forever: once every socket has borne its plant's HarvestCount times, it withers.</summary>
        protected override void OnProduceHarvested(ProduceSlot slot)
        {
            if (AllSlotsSpent())
            {
                _bearAgainAt = -1f;
                BeginWithering();
                return;
            }
            _bearAgainAt = Time.time + _regrowDelay;
        }

        private void LateUpdate()
        {
            if (_bearAgainAt < 0f || Time.time < _bearAgainAt) return;
            if (!PlayerManager.IsMaster) return;

            _bearAgainAt = -1f;
            Bear();
        }
    }
}
