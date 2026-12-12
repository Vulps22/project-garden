using Fusion;

namespace Vulps22.Test.GrowAGarden
{
    /// <summary>
    /// Something a player can put in the ground.
    ///
    /// A trait rather than "a Seed", deliberately. What a PlantSlot needs to know is who is offering,
    /// whose it is, and what should grow — none of which is specific to seeds. Planting a sword to
    /// grow an auto-harvester is then a prefab and an Inspector field rather than a refactor, and
    /// it costs nothing to leave the door open now.
    /// </summary>
    public interface IPlantable
    {
        /// <summary>Fusion id, so a PlantSlot can name this in an RPC.</summary>
        uint NetworkId { get; }

        /// <summary>Who owns this, and therefore who will own the PlantSlot it goes into.</summary>
        string OwnerId { get; }

        /// <summary>Who is physically holding it. Only the holder may ask to plant.</summary>
        string HolderId { get; }

        /// <summary>What grows when this is planted. Must be registered on SceneNetworking.</summary>
        NetworkObject PlantPrefab { get; }

        /// <summary>What is planted, by its scoped id in the database ("seed.tomato").</summary>
        string ItemId { get; }

        /// <summary>A dev item: what grows from it pays practice Thatch, which ends with the instance.</summary>
        bool IsDev { get; }

        /// <summary>Already planted, as this client has heard: it is on its way out of the world.</summary>
        bool IsPlanted { get; }

        /// <summary>True when this is in a state where planting is allowed at all.</summary>
        bool CanBePlanted { get; }

        /// <summary>Its slot row appeared. Runs on every client; take yourself out of the world.</summary>
        void ApplyPlanted();
    }
}
