using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The player's hand (GDD 14.4), laid out by <see cref="HandLayout"/>: every index showing, suits
    /// apart, rows for a long hand; legal cards lit and the rest shaded on your turn. A touch holds the
    /// card under it: the card comes to the front, lifted and enlarged, and sliding along the row
    /// moves the hold from card to card, each 48 dp wide to the finger. Letting go raises the held
    /// card; a tap on the raised card or a flick up plays it; <see cref="OneTap"/> plays on the first
    /// release. A lone legal card raises itself (the view plays it after a beat unless the hand is
    /// touched). Cards that just arrived stay lit for a second after the re-sort.
    /// </summary>
    public sealed class HandView
    {
        public const float NormalCardWidth = 180f;
        public const float LargeCardWidth = 210f;

        /// <summary>A card's height over its width (the theme's .hand .card).</summary>
        public const float CardAspect = 1.4f;

        /// <summary>How much bigger the larger index face draws the rank and suit (the theme's .face--large-index).</summary>
        public const float LargeIndexScale = 1.3f;

        /// <summary>The class on the card the finger holds.</summary>
        public const string HeldClass = "card--held";

        /// <summary>How long a picked-up card stays highlighted in the fan (GDD 14.6).</summary>
        public const int NewCardMs = 1000;

        /// <summary>Held cards show themselves after this even if their flight never lands.</summary>
        public const int HoldMaxMs = 2500;

        /// <summary>A release this far above where the finger took the card plays it.</summary>
        public const float FlickPixels = 60f;

        private readonly VisualElement _hand;
        private readonly List<CardElement> _cards = new List<CardElement>();
        private readonly HashSet<string> _new = new HashSet<string>();
        private readonly HashSet<string> _arriving = new HashSet<string>();
        private IReadOnlyList<string> _shown = Array.Empty<string>();
        private Func<string, bool> _legal = _ => false;
        private bool _myTurn;
        private string? _raised;
        private readonly VisualElement _fan = new VisualElement();
        private HandLayout _layout = HandLayout.For(Array.Empty<string>(), 1000f, NormalCardWidth, NormalCardWidth * CardAspect, 0f, 0f);
        private bool _pressing;
        private int _pointer;
        private string? _held;
        private bool _slid;
        private float _anchorY;
        private float _width;
        private float _roomHeight;

        public HandView(VisualElement hand)
        {
            _hand = hand;
            _hand.RegisterCallback<GeometryChangedEvent>(_ => Measure());
            _hand.RegisterCallback<PointerDownEvent>(OnDown);
            _hand.RegisterCallback<PointerMoveEvent>(OnMove);
            _hand.RegisterCallback<PointerUpEvent>(OnUp);
            _hand.RegisterCallback<PointerCancelEvent>(_ => Drop());
            _hand.RegisterCallback<PointerCaptureOutEvent>(_ => Drop());
            _fan.AddToClassList("hand__fan");
            // The face style comes as a class on the table; the first layout may come before it.
            _hand.RegisterCallback<AttachToPanelEvent>(_ => Rebuild());
        }

        /// <summary>Raised when the player plays a card.</summary>
        public event Action<string>? Played;

        /// <summary>Raised when the player taps a card that can't be played now.</summary>
        public event Action<string>? Refused;

        /// <summary>Raised on any touch of the hand; cancels the lone legal card's auto-play.</summary>
        public event Action? Touched;

        public bool OneTap { get; set; }

        /// <summary>The card raised by a first tap, waiting for the second; null when none is.</summary>
        public string? Raised => _raised;

        /// <summary>Raised when a first tap lifts a card (or the lifted card is played or dropped).</summary>
        public event Action? RaisedChanged;

        /// <summary>The one legal card the hand raised on its own, or null.</summary>
        public string? OnlyLegal { get; private set; }

        /// <summary>Must match the card width the theme gives (.card, or .cards--large .card).</summary>
        public float CardWidth { get; private set; } = NormalCardWidth;

        public float CardHeight => CardWidth * CardAspect;

        /// <summary>Where the cards sit now.</summary>
        public HandLayout Layout => _layout;

        /// <summary>The card the finger holds, or null.</summary>
        public string? Held => _held;

        public void SetLargeCards(bool large)
        {
            var width = large ? LargeCardWidth : NormalCardWidth;
            if (System.Math.Abs(width - CardWidth) > 0.1f)
            {
                CardWidth = width;
                Rebuild();
            }
        }

        /// <summary>The slot a card holds in the fan, in panel space; null before layout or when absent.</summary>
        public Rect? SlotOf(string card)
        {
            foreach (var element in _cards)
            {
                if (element.Card == card)
                {
                    var bounds = element.worldBound;
                    return bounds.width > 0f ? bounds : (Rect?)null;
                }
            }

            return null;
        }

        /// <summary>
        /// Picked-up cards keep their slots but stay out of sight until each one is
        /// <see cref="Reveal"/>ed as it flies in from the table (GDD 14.6); after
        /// <see cref="HoldMaxMs"/> they show themselves regardless.
        /// </summary>
        public void Hold(IEnumerable<string> cards)
        {
            foreach (var card in cards)
            {
                _arriving.Add(card);
            }

            foreach (var element in _cards)
            {
                element.EnableInClassList("card--arriving", _arriving.Contains(element.Card));
            }

            _hand.schedule.Execute(RevealAll).StartingIn(HoldMaxMs);
        }

        public bool IsHeld(string card) => _arriving.Contains(card);

        /// <summary>A held card landed: it appears in its slot, lit as new.</summary>
        public void Reveal(string card)
        {
            if (!_arriving.Remove(card))
            {
                return;
            }

            foreach (var element in _cards)
            {
                if (element.Card == card)
                {
                    element.RemoveFromClassList("card--arriving");
                }
            }

            MarkNew(new[] { card });
        }

        private void RevealAll()
        {
            if (_arriving.Count == 0)
            {
                return;
            }

            var held = new List<string>(_arriving);
            _arriving.Clear();
            foreach (var element in _cards)
            {
                element.RemoveFromClassList("card--arriving");
            }

            MarkNew(held);
        }

        /// <summary>Lights the cards that just joined the hand for a second (GDD 14.6).</summary>
        public void MarkNew(IEnumerable<string> cards)
        {
            foreach (var card in cards)
            {
                _new.Add(card);
            }

            foreach (var element in _cards)
            {
                element.EnableInClassList("card--new", _new.Contains(element.Card));
            }

            _hand.schedule.Execute(() =>
            {
                _new.Clear();
                foreach (var element in _cards)
                {
                    element.RemoveFromClassList("card--new");
                }
            }).StartingIn(NewCardMs);
        }

        public void Show(IReadOnlyList<string> cards, Func<string, bool> legal, bool myTurn)
        {
            _shown = cards;
            _legal = legal;
            _myTurn = myTurn;
            OnlyLegal = null;
            if (_raised != null && (!myTurn || !legal(_raised)))
            {
                _raised = null;
            }

            if (myTurn && _raised == null)
            {
                string? only = null;
                var count = 0;
                foreach (var card in cards)
                {
                    if (legal(card))
                    {
                        only = card;
                        count++;
                    }
                }

                if (count == 1)
                {
                    _raised = only;
                    OnlyLegal = only;
                }
            }

            Rebuild();
        }

        /// <summary>
        /// The fan's room is the width the table gives the hand, not the hand's own width: a hand that
        /// shrank to a few cards would otherwise lay a big pick-up out in that narrow box.
        /// </summary>
        private void Measure()
        {
            var parent = _hand.parent;
            var room = parent != null && parent.contentRect.width > 0f ? parent.contentRect.width : _hand.layout.width;
            var height = parent != null ? parent.contentRect.height : 0f;
            if (float.IsNaN(room) || room <= 0f || (Math.Abs(room - _width) <= 1f && Math.Abs(height - _roomHeight) <= 1f))
            {
                return;
            }

            _width = room;
            _roomHeight = float.IsNaN(height) ? 0f : height;
            Rebuild();
        }

        /// <summary>
        /// The rows a table this tall has room for, once the bars and the smallest rug have theirs
        /// (<see cref="TableReserve"/>): on a short screen (a 16:9 phone with large cards, a phone or
        /// tablet on its side) a long hand overlaps more instead of running off the bottom.
        /// </summary>
        public static int RowsFor(float tableHeight, float cardHeight, float peek)
        {
            if (tableHeight <= 0f || peek <= 0f)
            {
                return HandLayout.MaxRows;
            }

            var rows = 1 + (int)Math.Floor((tableHeight - TableReserve - cardHeight) / peek);
            return Math.Max(1, Math.Min(rows, HandLayout.MaxRows));
        }

        /// <summary>
        /// The table's height that is not the hand's cards: the top bar, the player's strip, the quick
        /// chat and the hand's padding (about 560), and the rug at its smallest (720, the theme's
        /// min-height for .table__zone on a phone).
        /// </summary>
        public const float TableReserve = 1280f;

        private void Rebuild()
        {
            _fan.Clear();
            _cards.Clear();
            if (_fan.parent != _hand)
            {
                _hand.Clear();
                _hand.Add(_fan);
            }

            var room = _width > 0f ? _width : 1000f;
            var scale = LargeIndex() ? LargeIndexScale : 1f;
            var peek = HandLayout.PeekFor(CardHeight) * scale;
            _layout = HandLayout.For(_shown, room, CardWidth, CardHeight, HandLayout.MinStripFor(CardWidth) * scale, peek, RowsFor(_roomHeight, CardHeight, peek));
            // The cards sit at their slots, left to right in every locale: the index is in each card's
            // top-left corner, so a mirrored fan would cover every index.
            _fan.style.width = room;
            _fan.style.height = _layout.Height;
            _fan.style.alignSelf = Align.Center;
            _fan.style.flexShrink = 0;
            for (var i = 0; i < _shown.Count; i++)
            {
                var card = _shown[i];
                var slot = _layout.Slots[i];
                var element = new CardElement().Show(card);
                var legal = _myTurn && _legal(card);
                element.EnableInClassList("card--legal", legal);
                element.EnableInClassList("card--dim", _myTurn && !legal);
                element.EnableInClassList("card--raised", card == _raised);
                element.EnableInClassList("card--new", _new.Contains(card));
                element.EnableInClassList("card--arriving", _arriving.Contains(card));
                element.style.position = Position.Absolute;
                element.style.left = slot.X;
                element.style.top = slot.Y;
                element.style.rotate = new Rotate(slot.Tilt);
                // The screen reader names the card and a double tap plays it, or says why not (GDD 27).
                var spoken = _myTurn && !legal ? Accessibility.Speech.CannotPlay(card) : Accessibility.Speech.Card(card);
                Accessibility.Accessible.Set(element, spoken, UnityEngine.Accessibility.AccessibilityRole.Button, () => Activate(card));
                _cards.Add(element);
                _fan.Add(element);
            }

            // A redraw under the finger keeps the hold while the card is still in the hand.
            if (_held != null)
            {
                var index = IndexOf(_held);
                if (index < 0)
                {
                    Drop();
                }
                else
                {
                    ShowHeld(index);
                }
            }
        }

        /// <summary>The larger index face (a class on an ancestor, <see cref="Theme.CosmeticArt.ApplyFace"/>) needs wider strips and more of a back row showing.</summary>
        private bool LargeIndex()
        {
            for (VisualElement? e = _hand; e != null; e = e.parent)
            {
                if (e.ClassListContains(Theme.CosmeticArt.LargeIndexClass))
                {
                    return true;
                }
            }

            return false;
        }

        private int IndexOf(string card)
        {
            for (var i = 0; i < _cards.Count; i++)
            {
                if (_cards[i].Card == card)
                {
                    return i;
                }
            }

            return -1;
        }

        private static CardElement? CardOf(IEventHandler? target) =>
            target as CardElement ?? (target as VisualElement)?.GetFirstAncestorOfType<CardElement>();

        private void OnDown(PointerDownEvent evt)
        {
            if (evt.button > 0)
            {
                return;
            }

            Touched?.Invoke();
            var at = _fan.WorldToLocal(evt.position);
            var index = _layout.At(at.x, at.y);
            if (index < 0 && CardOf(evt.target) is { } touched)
            {
                index = IndexOf(touched.Card);
            }

            if (index < 0)
            {
                return;
            }

            _pressing = true;
            _pointer = evt.pointerId;
            _slid = false;
            _anchorY = evt.position.y;
            if (_hand.panel != null)
            {
                _hand.CapturePointer(evt.pointerId);
            }

            ShowHeld(index);
        }

        private void OnMove(PointerMoveEvent evt)
        {
            if (!_pressing || evt.pointerId != _pointer || _held == null)
            {
                return;
            }

            var next = _layout.Slide(IndexOf(_held), _fan.WorldToLocal(evt.position).x);
            if (next >= 0 && _cards[next].Card != _held)
            {
                _slid = true;
                _anchorY = evt.position.y;
                ShowHeld(next);
            }

            // A flick is measured from the lowest point the finger reached on this card.
            _anchorY = Math.Max(_anchorY, evt.position.y);
        }

        private void OnUp(PointerUpEvent evt)
        {
            if (!_pressing)
            {
                // A release with no press of ours (a synthetic tap): the card it landed on.
                if (CardOf(evt.target) is { } tapped)
                {
                    Release(tapped.Card, false, false);
                }

                return;
            }

            if (evt.pointerId != _pointer)
            {
                return;
            }

            var card = _held;
            var flick = _anchorY - evt.position.y > FlickPixels;
            var slid = _slid;
            Drop();
            if (card != null)
            {
                Release(card, flick, slid);
            }
        }

        /// <summary>Ends a hold without choosing a card.</summary>
        private void Drop()
        {
            var pressing = _pressing;
            _pressing = false;
            if (_held != null)
            {
                _held = null;
                ShowHeld(-1);
            }

            if (pressing && _hand.panel != null && _hand.HasPointerCapture(_pointer))
            {
                _hand.ReleasePointer(_pointer);
            }
        }

        /// <summary>
        /// The held card comes to the front of the fan, lifted and enlarged by the theme; the others
        /// go back to their order.
        /// </summary>
        private void ShowHeld(int index)
        {
            _held = index >= 0 ? _cards[index].Card : null;
            for (var i = 0; i < _cards.Count; i++)
            {
                _cards[i].EnableInClassList(HeldClass, i == index);
                if (i != index)
                {
                    _cards[i].BringToFront();
                }
            }

            if (index >= 0)
            {
                _cards[index].BringToFront();
            }
        }

        private void Release(string card, bool flick, bool slid)
        {
            if (!_myTurn || !_legal(card))
            {
                Refused?.Invoke(card);
                return;
            }

            if (flick || OneTap || (!slid && card == _raised))
            {
                _raised = null;
                RaisedChanged?.Invoke();
                Played?.Invoke(card);
                return;
            }

            _raised = card;
            foreach (var other in _cards)
            {
                other.EnableInClassList("card--raised", other.Card == card);
            }

            RaisedChanged?.Invoke();
        }

        /// <summary>A screen reader's double tap: plays the card at once when it is legal, else the refusal says why.</summary>
        private void Activate(string card)
        {
            if (!_myTurn || !_legal(card))
            {
                Refused?.Invoke(card);
                return;
            }

            _raised = null;
            Played?.Invoke(card);
        }
    }
}
