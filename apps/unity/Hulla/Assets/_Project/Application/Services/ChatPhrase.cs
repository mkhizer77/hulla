using System.Collections.Generic;

namespace Hulla.Application.Services
{
    /// <summary>One quick-chat phrase from content/quick-chat (GDD 13.3): the id on the wire, the text shown, and when it fits.</summary>
    public readonly struct ChatPhrase
    {
        /// <summary>The games as content names them in a phrase's `game`.</summary>
        public const string Thulla = "thulla";
        public const string Rung = "rung";

        /// <param name="context">When the phrase fits (`gave_thulla`, `opponent_slow`, `any`…); drives the table's strip.</param>
        /// <param name="game">The only game whose tables may send it; null when every game may.</param>
        public ChatPhrase(string id, string text, string translation, string tab, string context = "any", string? game = null)
        {
            Game = game;
            Id = id;
            Text = text;
            Translation = translation;
            Tab = tab;
            Context = context;
        }

        public string Id { get; }

        public string Text { get; }

        public string Translation { get; }

        public string Tab { get; }

        public string Context { get; }

        public string? Game { get; }

        /// <summary>Whether a table playing `game` may send it: the server refuses another game's own lines.</summary>
        public bool Fits(string game) => Game == null || Game == game;

        /// <summary>The phrases a table playing `game` may send, in the pack's order.</summary>
        public static IReadOnlyList<ChatPhrase> For(IReadOnlyList<ChatPhrase> phrases, string game)
        {
            var fitting = new List<ChatPhrase>(phrases.Count);
            foreach (var phrase in phrases)
            {
                if (phrase.Fits(game))
                {
                    fitting.Add(phrase);
                }
            }

            return fitting;
        }
    }
}
