using System.Collections.Generic;
using Hulla.Presentation.Theme;

namespace Hulla.Presentation.Screens.Lobby
{
    /// <summary>One rule on the lobby's rules card: a small icon and a few words ("20 s turns").</summary>
    public readonly struct RuleChip
    {
        public RuleChip(ChunkyIconKind icon, string text)
        {
            Icon = icon;
            Text = text;
        }

        public ChunkyIconKind Icon { get; }

        public string Text { get; }
    }

    /// <summary>
    /// What the lobby's rules card shows (redesign, 1 Dec): a title ("Room rules", or a Rung rule set's
    /// name), an optional line under it, and the rules that matter as chips, from the room's real settings.
    /// </summary>
    public sealed class LobbyRules
    {
        public LobbyRules(string title, string? line, IReadOnlyList<RuleChip> chips)
        {
            Title = title;
            Line = line;
            Chips = chips;
        }

        public string Title { get; }

        public string? Line { get; }

        public IReadOnlyList<RuleChip> Chips { get; }
    }
}
