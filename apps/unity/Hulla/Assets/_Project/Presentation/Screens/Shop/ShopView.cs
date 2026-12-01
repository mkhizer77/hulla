using System;
using Hulla.Application.Economy;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Text;
using Hulla.Presentation.Theme;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Shop
{
    /// <summary>
    /// The shop and collection in one (GDD 12.11): this week's spotlight, then one category at a
    /// time with a swatch, rarity and price, Buy (after a confirm) or Equip for what you own.
    /// </summary>
    public sealed class ShopView : IDisposable
    {
        private readonly ShopViewModel _model;
        private readonly Action<ShopItem> _buy;
        private readonly Action<ShopItem> _equip;
        private readonly VisualElement _list;
        private readonly VisualElement _categories;
        private readonly Label _status;

        private readonly VisualElement _root;
        private readonly PurchasesViewModel? _purchases;

        /// <param name="purchases">Store purchases for the Gems tab; null leaves the tab out.</param>
        public ShopView(VisualElement root, ShopViewModel model, Action back, Action<ShopItem> buy, Action<ShopItem> equip, PurchasesViewModel? purchases = null)
        {
            _model = model;
            _purchases = purchases;
            _buy = buy;
            _equip = equip;
            _root = root;
            root.Q<Label>("title").text = UiText.Bazaar;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            _list = root.Q<VisualElement>("list");
            _categories = root.Q<VisualElement>("categories");
            _status = root.Q<Label>("status");
            // Gems first: the one tab that sells for money, so it is never scrolled out of sight.
            if (_purchases != null)
            {
                var gems = new Button(() => _model.Show(StoreView.Category)) { text = UiText.StoreTab, name = "cat-" + StoreView.Category };
                gems.AddToClassList("chip");
                gems.AddToClassList("shop__chip");
                _categories.Add(gems);
                _purchases.Changed += Refresh;
            }

            foreach (var category in ShopViewModel.Categories)
            {
                var chip = new Button(() => _model.Show(category)) { text = ItemText.Category(category), name = "cat-" + category };
                chip.AddToClassList("chip");
                chip.AddToClassList("shop__chip");
                _categories.Add(chip);
            }

            // The row scrolls sideways: its right end fades so the cut-off chip reads as "more".
            var tabs = root.Q<ScrollView>("tabs");
            if (tabs != null)
            {
                Theme.EdgeFade.On(tabs);
            }

            _model.Changed += Refresh;
            Refresh();
        }

        public void Dispose()
        {
            _model.Changed -= Refresh;
            if (_purchases != null)
            {
                _purchases.Changed -= Refresh;
            }
        }

        /// <summary>
        /// The shop (design: Shop): both balances on the top's wallet pill, the spotlight card with its days,
        /// the category chips, then a two-column grid where each tile shows its art, name and one chip
        /// for its state. A tile opens the item sheet; buying happens there, with one confirm only.
        /// </summary>
        private void Refresh()
        {
            // Until the server has sent the balances the pill is empty, not zero, and nothing is marked out of reach.
            Navigation.TopBar.Wallet(_root, _model.Coins, _model.Gems);
            _status.text = "";
            foreach (var chip in _categories.Children())
            {
                chip.EnableInClassList("chip--on", chip.name == "cat-" + _model.Category);
            }

            _list.Clear();
            if (_purchases != null && _model.Category == StoreView.Category)
            {
                _status.text = _purchases.ErrorCode != null ? UiText.Error(_purchases.ErrorCode) : "";
                StoreView.Fill(_list, _root, _purchases, StoreRetry);
                return;
            }

            if (_model.ErrorCode != null && _model.Shown.Count == 0 && _model.Spotlight.Count == 0)
            {
                ListState.Error(_list, _model.ErrorCode, Retry);
                return;
            }

            if (_model.ErrorCode != null)
            {
                _status.text = UiText.Error(_model.ErrorCode);
            }

            if (_model.Catalog == null)
            {
                ListState.Loading(_list);
                return;
            }

            var spotlight = _model.Spotlight;
            if (spotlight.Count > 0)
            {
                _list.Add(SpotlightCard(spotlight[0]));
            }

            if (_model.Shown.Count == 0)
            {
                var other = _model.OtherStocked;
                ListState.Empty(_list, UiText.NothingThisWeek, other == null ? null : UiText.SeeOtherItems, other == null ? null : () => _model.Show(other));
                return;
            }

            var grid = new VisualElement();
            grid.AddToClassList("shop__grid");
            foreach (var item in _model.Shown)
            {
                grid.Add(Tile(item));
            }

            _list.Add(grid);
        }

        /// <summary>Loads the catalog again after an error; null hides Retry.</summary>
        public Action? Retry { get; set; }

        /// <summary>Where coins are earned (Missions), offered on an item the coins don't reach; null keeps the plain "short" line.</summary>
        public Action? EarnCoins { get; set; }

        /// <summary>Connects to the phone's store again when the Gems tab found it away; null hides Retry.</summary>
        public Action? StoreRetry { get; set; }

        /// <summary>Whether a rewarded ad for a 24-hour table trial can be offered (GDD 13.6); null never offers it.</summary>
        public Func<bool>? TrialOffered { get; set; }

        /// <summary>Watches the ad for a trial of the table.</summary>
        public Action<ShopItem>? WatchForTrial { get; set; }

        private VisualElement SpotlightCard(ShopItem item)
        {
            var card = new Button(() => OpenItem(item)) { text = "" };
            card.AddToClassList("shop__spotlight");
            var days = ((int)DayOfWeek.Monday - (int)DateTime.Now.DayOfWeek + 7) % 7;
            var head = new Label(Strings.Format(UiText.SpotlightDays, days == 0 ? 7 : days)) { pickingMode = PickingMode.Ignore };
            head.AddToClassList("shop__spotlight-head");
            card.Add(head);
            var name = new Label(ItemText.Name(item.Id)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("shop__spotlight-name");
            card.Add(name);
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("shop__spotlight-row");
            var art = ItemArt(item);
            art.AddToClassList("shop__art--large");
            row.Add(art);
            row.Add(StateChip(item));
            card.Add(row);
            return card;
        }

        private VisualElement Tile(ShopItem item)
        {
            var tile = new Button(() => OpenItem(item)) { text = "" };
            tile.AddToClassList("shop__tile");
            var name = new Label(ItemText.Name(item.Id)) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("shop__tile-name");
            tile.Add(name);
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("shop__tile-row");
            row.Add(ItemArt(item));
            row.Add(StateChip(item));
            tile.Add(row);
            return tile;
        }

        /// <summary>The one chip that says the state: the price, Owned · Equip, or Equipped.</summary>
        private Label StateChip(ShopItem item)
        {
            var chip = new Label(item.Equipped ? UiText.Equipped : item.Owned ? UiText.OwnedEquip : Price(item)) { pickingMode = PickingMode.Ignore };
            chip.AddToClassList("shop__state");
            chip.EnableInClassList("shop__state--equipped", item.Equipped);
            chip.EnableInClassList("shop__state--owned", item.Owned && !item.Equipped);
            chip.EnableInClassList("shop__state--price", !item.Owned);
            chip.EnableInClassList("shop__state--short", !item.Owned && !_model.CanAfford(item));
            return chip;
        }

        /// <summary>
        /// The item's own art (GDD 12.11): its picture, or for a card face the king of hearts drawn in that
        /// style. An item without a picture yet keeps a drawn stand-in in its own colour.
        /// </summary>
        public static VisualElement ItemArt(ShopItem item)
        {
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.AddToClassList("shop__art");
            art.AddToClassList("shop__art--" + item.Category);
            if (item.Category == "cardFace")
            {
                art.AddToClassList("shop__art--face");
                CosmeticArt.ApplyFace(art, item.Id);
                var card = new TableKit.CardElement().Show("KH");
                card.pickingMode = PickingMode.Ignore;
                art.Add(card);
                return art;
            }

            if (CosmeticArt.Has(item.Id))
            {
                art.AddToClassList("shop__art--picture");
                CosmeticArt.Apply(art, item.Id);
                if (item.Category == "table")
                {
                    // A table reads as a table with a hand of cards on its felt, not as an empty frame
                    // (UI audit, 1 Dec: the Marble spotlight looked like a missing picture).
                    var cards = new VisualElement { pickingMode = PickingMode.Ignore };
                    cards.AddToClassList("shop__table-cards");
                    art.Add(cards);
                }

                return art;
            }

            var inner = new VisualElement { pickingMode = PickingMode.Ignore };
            inner.AddToClassList("shop__art-inner");
            inner.style.backgroundColor = CosmeticLook.Swatch(item.Id, item.Category);
            art.Add(inner);
            var motif = new VisualElement { pickingMode = PickingMode.Ignore };
            motif.AddToClassList("shop__art-motif");
            inner.Add(motif);
            return art;
        }

        /// <summary>The item sheet (design: Shop item): large art, name, type and rarity, one button, the balance.</summary>
        private void OpenItem(ShopItem item)
        {
            var panel = Navigation.Sheet.Open(_root, ItemText.Name(item.Id));
            panel.AddToClassList("item-sheet");
            var art = ItemArt(item);
            art.AddToClassList("shop__art--sheet");
            panel.Add(art);
            var kind = Navigation.Sheet.Line(Strings.Format(UiText.ItemTypeRarity, ItemText.Category(item.Category), ItemText.Rarity(item.Rarity)), "rarity--" + item.Rarity);
            panel.Add(kind);
            Button action;
            Label? shortLine = null;
            if (item.Equipped)
            {
                action = Navigation.Sheet.Button(UiText.Equipped, () => { }, "");
                action.SetEnabled(false);
            }
            else if (item.Owned)
            {
                action = Navigation.Sheet.Button(UiText.Equip, () =>
                {
                    Navigation.Sheet.Close(panel);
                    _equip(item);
                }, "yes");
            }
            else if (_model.CanAfford(item))
            {
                action = Navigation.Sheet.Button(Strings.Format(UiText.BuyEquip, Price(item)), () =>
                {
                    Navigation.Sheet.Close(panel);
                    _buy(item);
                }, "yes");
            }
            else if (item.Gems > 0 && _purchases != null && _purchases.Ready)
            {
                // Short of gems: the button leads to the gem packs instead of a dead end.
                action = Navigation.Sheet.Button(UiText.GetGems, () =>
                {
                    Navigation.Sheet.Close(panel);
                    _model.Show(StoreView.Category);
                }, "yes");
            }
            else if (item.Gems == 0 && EarnCoins != null)
            {
                // Short of coins: the button leads to Missions, where coins are earned, and a line says how many.
                action = Navigation.Sheet.Button(UiText.EarnCoins, () =>
                {
                    Navigation.Sheet.Close(panel);
                    EarnCoins();
                }, "yes");
                shortLine = Navigation.Sheet.Line(Strings.Format(UiText.CoinsShortLine, Strings.Format(UiText.PriceCoins, item.Coins - (_model.Coins ?? 0))), "item-sheet__short");
            }
            else
            {
                var missing = item.Gems > 0 ? item.Gems - (_model.Gems ?? 0) : item.Coins - (_model.Coins ?? 0);
                action = Navigation.Sheet.Button(Strings.Format(UiText.CoinsShort, item.Gems > 0 ? Strings.Format(UiText.PriceGems, missing) : Strings.Format(UiText.PriceCoins, missing)), () => { }, "");
                action.SetEnabled(false);
            }

            action.AddToClassList("item-sheet__action");
            if (_model.Busy != null)
            {
                action.SetEnabled(false);
            }

            panel.Add(action);
            if (shortLine != null)
            {
                panel.Add(shortLine);
            }

            if (!item.Owned && item.Category == "table" && WatchForTrial != null && TrialOffered?.Invoke() == true)
            {
                var trial = Navigation.Sheet.Button(UiText.TryTableForAd, () =>
                {
                    Navigation.Sheet.Close(panel);
                    WatchForTrial(item);
                }, "teal");
                trial.AddToClassList("item-sheet__action");
                panel.Add(trial);
            }

            if (_model.Coins != null && _model.Gems != null)
            {
                panel.Add(Navigation.Sheet.Line(Strings.Format(UiText.YouHave, _model.Coins.Value, _model.Gems.Value), "item-sheet__balance"));
            }
        }

        public static string Price(ShopItem item) =>
            item.Gems > 0 ? Strings.Format(UiText.PriceGems, item.Gems) : item.Coins > 0 ? Strings.Format(UiText.PriceCoins, item.Coins) : UiText.Free;
    }
}
