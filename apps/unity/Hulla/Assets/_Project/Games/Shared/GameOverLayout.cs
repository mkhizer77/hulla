using UnityEngine.UIElements;

namespace Hulla.Games.Shared
{
    /// <summary>
    /// The parts both games' game-over screens share (owner, 2 Dec, concept set B): the title on a cream
    /// ribbon, and one block of actions laid out the same way in Thulla and Rung. Two choices (owner,
    /// 10 Dec): Lobby and Play again side by side with a round Share beside them, then Leave as a small
    /// link. Rules, the fair deal and switching games live in the lobby and the table menu.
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
        public static VisualElement Actions(Button primary, Button share, Button lobby, Button leave)
        {
            var box = new VisualElement { name = "go-actions" };
            box.AddToClassList("go__actions");
            var main = new VisualElement { name = "go-main" };
            main.AddToClassList("go__row");
            lobby.RemoveFromClassList("button--small");
            lobby.RemoveFromClassList("button--quiet");
            lobby.AddToClassList("go__lobby");
            primary.AddToClassList("go__primary");
            ShareIcon(share);
            main.Add(lobby);
            main.Add(primary);
            main.Add(share);
            box.Add(main);
            leave.AddToClassList("go__leave");
            leave.RemoveFromClassList("button--small");
            leave.RemoveFromClassList("button--quiet");
            if (leave.text.Length > 0)
            {
                // A small underlined link in both games, its words on a label of their own.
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
