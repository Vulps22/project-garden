namespace Vulps22.Test.GrowAGarden.Economy
{
    public class PlayerBalance
    {
        private readonly string _id;
        private readonly string _name;
        private readonly int _balance;

        /// <summary>A player's balance as the database has it.</summary>
        /// <param name="id">The player's platform ID.</param>
        /// <param name="name">The player's display name.</param>
        /// <param name="balance">The current Thatch balance.</param>
        public PlayerBalance(string id, string name, int balance)
        {
            _id = id;
            _name = name;
            _balance = balance;
        }

        /// <summary>Returns the player's platform ID.</summary>
        public string GetID() => _id;

        /// <summary>Returns the player's display name.</summary>
        public string GetPlayerName() => _name;

        /// <summary>Returns the player's current Thatch balance.</summary>
        public int GetBalance() => _balance;
    }
}
