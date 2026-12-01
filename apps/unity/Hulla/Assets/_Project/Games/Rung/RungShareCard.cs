using System;
using Hulla.Application.Table;
using Hulla.Presentation.TableKit;
using Hulla.Presentation.Text;
using Hulla.Protocol;
using UnityEngine.UIElements;

namespace Hulla.Games.Rung
{
    /// <summary>
    /// The Rung deal result as a share card (GDD 10.9, Rung design 9.3): the winning pair on the stamp
    /// (a court gets its own word), the four players by pair with their faces, the tricks and the bazi
    /// score, and a footer with the room code. The same card kit as Thulla's, built for CardRenderer.
    /// </summary>
    public static class RungShareCard
    {
        public static void Build(VisualElement root, TableModel model, Func<long, string> nameOf, string footer, bool story)
        {
            var result = model.Rung.LastResult ?? throw new InvalidOperationException("no deal result to share");
            var winners = result.WinnerTeam;
            var card = new VisualElement();
            card.AddToClassList("share-card");
            if (story)
            {
                card.AddToClassList("share-card--story");
            }

            root.Add(card);
            card.Add(Text(UiText.AppName, "share-card__brand"));
            card.Add(Text(UiText.GameRung, "share-card__game"));

            var stamp = new VisualElement();
            stamp.AddToClassList("share-card__stamp");
            stamp.Add(Text(Headline(model).ToUpperInvariant(), "share-card__stamp-title"));
            stamp.Add(Text(Strings.Format(RungText.SharePair, nameOf(winners), nameOf(winners + 2)), "share-card__stamp-name"));
            card.Add(stamp);

            // The winning pair first, then the other pair, each player with their face.
            var list = new VisualElement();
            list.AddToClassList("share-card__order");
            foreach (var seat in new[] { winners, winners + 2, 1 - winners, 3 - winners })
            {
                var row = Row(seat, nameOf(seat), AvatarOf(model, seat), seat == model.MySeat);
                row.EnableInClassList("share-card__row--loser", RungModel.TeamOf(seat) != winners);
                list.Add(row);
            }

            card.Add(list);
            var counts = result.Counts;
            if (counts != null && counts.Count >= 2)
            {
                card.Add(Text(Strings.Format(RungText.ShareTricks, counts[(int)winners], counts[1 - (int)winners]), "share-card__highlight"));
            }

            var points = model.Rung.Teams?.Points;
            if (points != null && points.Count >= 2)
            {
                card.Add(Text(Strings.Format(RungText.Bazi, points[(int)winners], points[1 - (int)winners]), "share-card__highlight"));
            }

            var spacer = new VisualElement();
            spacer.style.flexGrow = 1;
            card.Add(spacer);
            card.Add(Text(footer, "share-card__footer"));
        }

        /// <summary>The stamp's word: the court, or the bazi or the deal won.</summary>
        public static string Headline(TableModel model)
        {
            var result = model.Rung.LastResult;
            return result?.Kind == RungOutcomeKind.Court52 ? RungText.Court52
                : result?.Kind == RungOutcomeKind.Court ? RungText.Court
                : model.Rung.BaziFinished ? RungText.ShareStampBazi
                : RungText.ShareStampDeal;
        }

        private static string? AvatarOf(TableModel model, long seat) =>
            seat >= 0 && seat < model.Seats.Count ? model.Seats[(int)seat].Avatar : null;

        private static VisualElement Row(long seat, string name, string? avatarId, bool me)
        {
            var row = new VisualElement();
            row.AddToClassList("share-card__row");
            if (me)
            {
                row.AddToClassList("share-card__row--me");
            }

            var avatar = new VisualElement();
            avatar.AddToClassList("share-card__avatar");
            var initial = Text(name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?", "share-card__initial");
            avatar.Add(initial);
            var face = AvatarArt.Find(avatarId);
            if (face != null)
            {
                avatar.AddToClassList(AvatarArt.ImageClass);
                avatar.style.backgroundImage = new StyleBackground(face);
                initial.style.display = DisplayStyle.None;
            }
            else
            {
                avatar.AddToClassList("share-card__avatar--" + (seat % 6));
            }

            row.Add(avatar);
            row.Add(Text(name, "share-card__name"));
            return row;
        }

        private static Label Text(string text, string cls)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            return label;
        }
    }
}
