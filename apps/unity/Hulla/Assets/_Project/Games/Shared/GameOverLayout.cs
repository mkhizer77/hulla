using UnityEngine.UIElements;

namespace Hulla.Games.Shared
{
    /// <summary>
    /// The parts both games' game-over screens share (owner, 2 Dec, concept set B): the title on a cream
    /// ribbon, and one block of actions laid out the same way in Thulla and Rung, so Share, Change rules
    /// and Fair deal look and sit alike: the main button with a round Share beside it, Change rules and
    /// Fair deal side by side under them, any extra row, then Leave as a quiet link.
    /// </summary>
    public static class GameOverLayout
    {
        /// <summary>Puts <paramref name="title"/> on the ribbon and returns the ribbon.</summary>
        public static VisualElement Ribbon(Label title)
        {
            var ribbon = new VisualElement { name = "go-ribbon", pickingMode = PickingMode.Ignore };
            ribbon.AddToClassList("go__ribbon");
            title.AddToClassList("go__ribbon-text");
            title.pickingMode = PickingMode.Ignore;
            ribbon.Add(title);
            return ribbon;
        }

        /// <summary>The action block; the buttons keep their handlers and are only moved and styled.</summary>
        public static VisualElement Actions(Button primary, Button share, Button changeRules, Button fair, VisualElement? extra, Button leave)
        {
            var box = new VisualElement { name = "go-actions" };
            box.AddToClassList("go__actions");
            var main = new VisualElement { name = "go-main" };
            main.AddToClassList("go__row");
            primary.AddToClassList("go__primary");
            ShareIcon(share);
            main.Add(primary);
            main.Add(share);
            box.Add(main);
            var pair = new VisualElement { name = "go-pair" };
            pair.AddToClassList("go__row");
            pair.AddToClassList("go__row--pair");
            // The concept's short label; the question stays as the button's tooltip for a screen reader.
            fair.tooltip = fair.text;
            fair.text = Hulla.Presentation.Text.UiText.FairDealButton;
            foreach (var button in new[] { changeRules, fair })
            {
                button.RemoveFromClassList("button--small");
                button.RemoveFromClassList("button--quiet");
                button.AddToClassList("go__secondary");
                pair.Add(button);
            }

            box.Add(pair);
            if (extra != null)
            {
                extra.AddToClassList("go__extra");
                box.Add(extra);
            }

            leave.AddToClassList("go__leave");
            leave.RemoveFromClassList("button--small");
            leave.RemoveFromClassList("button--quiet");
            if (leave.text.Length > 0)
            {
                // A quiet underlined link in both games, its words on a label of their own.
                var words = new Label(leave.text) { pickingMode = PickingMode.Ignore };
                leave.tooltip = leave.text;
                leave.text = "";
                leave.Add(words);
            }

            foreach (var words in leave.Query<Label>().ToList())
            {
                words.AddToClassList("go__leave-text");
            }

            box.Add(leave);
            return box;
        }

        /// <summary>Share is a round teal button with the share mark; its words stay for the screen reader.</summary>
        private static void ShareIcon(Button share)
        {
            share.RemoveFromClassList("button--small");
            share.RemoveFromClassList("button--quiet");
            share.AddToClassList("go__share");
            if (share.tooltip == null || share.tooltip.Length == 0)
            {
                share.tooltip = share.text;
            }

            share.text = "";
            if (share.Q(className: "go__share-icon") == null)
            {
                var icon = new VisualElement { pickingMode = PickingMode.Ignore };
                icon.AddToClassList("go__share-icon");
                share.Add(icon);
            }
        }
    }
}
