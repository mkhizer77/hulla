using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The player's fanned hand (GDD 14.4): at least a 22 px strip per card, rows when it must wrap,
    /// legal cards lit and the rest dimmed on your turn. Touching a card lifts it; tap to raise, tap
    /// again or flick up to play; <see cref="OneTap"/> plays on the first tap. Dragging along the fan
    /// magnifies the card under the finger and releasing raises it. A lone legal card raises itself
    /// (the view plays it after a beat unless the hand is touched). Cards that just arrived stay lit
    /// for a second after the re-sort.
    /// </summary>
    public sealed class HandView
    {
        public const float NormalCardWidth = 196f;
        public const float LargeCardWidth = 228f;

        /// <summary>How long a picked-up card stays highlighted in the fan (GDD 14.6).</summary>
        public const int NewCardMs = 1000;

        /// <summary>Held cards show themselves after this even if their flight never lands.</summary>
        public const int HoldMaxMs = 2500;

        /// <summary>
        /// Space kept at each side of the hand for the tilted end cards: small, so a long hand spreads
        /// over the whole width (playtest, 30 Nov: thirteen Rung cards overlapped more than they needed).
        /// </summary>
        private const float ArcMargin = 10f;
        private const float FlickPixels = 40f;

        private readonly VisualElement _hand;
        private readonly List<CardElement> _cards = new List<CardElement>();
        private readonly HashSet<string> _new = new HashSet<string>();
        private readonly HashSet<string> _arriving = new HashSet<string>();
        private readonly HashSet<string> _picked = new HashSet<string>();
        private string? _gotThulla;
        private IReadOnlyList<string> _shown = Array.Empty<string>();
        private Func<string, bool> _legal = _ => false;
        private bool _myTurn;
        private string? _raised;
        private CardElement? _pressed;
        private float _pressY;
        private float _width;

        public HandView(VisualElement hand)
        {
            _hand = hand;
            _hand.RegisterCallback<GeometryChangedEvent>(_ => Measure());
            _hand.RegisterCallback<PointerMoveEvent>(OnMove);
            _hand.RegisterCallback<PointerLeaveEvent>(_ => Hover(null));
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

        /// <summary>The words on the tag over the thulla card just picked up.</summary>
        public string ThullaTag { get; set; } = "";

        /// <summary>
        /// Cards that came in from a pick-up or a draw keep a glow until the player plays their next card,
        /// and the card that was the thulla wears a tag, so the player can find them in the sorted fan
        /// (playtest, 10 Dec: picked-up cards vanished into the hand).
        /// </summary>
        public void MarkPicked(IEnumerable<string> cards, string? thulla)
        {
            _picked.Clear();
            foreach (var card in cards)
            {
                _picked.Add(card);
            }

            _gotThulla = thulla != null && _picked.Contains(thulla) ? thulla : null;
            Rebuild();
        }

        public void ClearPicked()
        {
            if (_picked.Count == 0)
            {
                return;
            }

            _picked.Clear();
            _gotThulla = null;
            Rebuild();
        }

        public IReadOnlyCollection<string> Picked => _picked;

        public string? GotThulla => _gotThulla;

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
            if (float.IsNaN(room) || room <= 0f || Math.Abs(room - _width) <= 1f)
            {
                return;
            }

            _width = room;
            Rebuild();
        }

        private void Rebuild()
        {
            _hand.Clear();
            _cards.Clear();
            // Leave room for the arc: the end cards tilt outwards past their slot.
            var width = (_width > 0f ? _width : 1000f) - 2f * ArcMargin;
            var fan = HandFan.For(_shown.Count, width, CardWidth);
            VisualElement? row = null;
            for (var i = 0; i < _shown.Count; i++)
            {
                if (i % fan.PerRow == 0)
                {
                    row?.AddToClassList("hand__row--stacked");
                    row = new VisualElement();
                    row.AddToClassList("hand__row");
                    // A fan of cards is not text: the index sits in each card's top-left corner, so the
                    // row keeps running left to right in a right-to-left locale too. Mirrored, the
                    // overlap would cover every index and the row would run one card wider than its room.
                    row.style.flexDirection = FlexDirection.Row;
                    _hand.Add(row);
                }

                var card = _shown[i];
                var element = new CardElement().Show(card);
                var legal = _myTurn && _legal(card);
                element.EnableInClassList("card--legal", legal);
                element.EnableInClassList("card--dim", _myTurn && !legal);
                element.EnableInClassList("card--raised", card == _raised);
                element.EnableInClassList("card--new", _new.Contains(card));
                element.EnableInClassList("card--arriving", _arriving.Contains(card));
                element.EnableInClassList("card--picked", _picked.Contains(card));
                element.EnableInClassList("card--got-thulla", card == _gotThulla);
                if (card == _gotThulla && ThullaTag.Length > 0)
                {
                    var tag = new Label(ThullaTag) { pickingMode = PickingMode.Ignore };
                    tag.AddToClassList("card__tag");
                    element.Add(tag);
                }
                // Each card has its slot on the fan; the slots are absolute so a playable card can be drawn
                // in front of its neighbours without moving (UI audit redesign, 1 Dec).
                var inRow = Math.Min(fan.PerRow, _shown.Count - (i / fan.PerRow) * fan.PerRow);
                if (i % fan.PerRow == 0)
                {
                    row.style.width = CardWidth + ((inRow - 1) * fan.Strip);
                    row.style.height = (CardWidth * CardAspect) + ArcDrop;
                }

                element.style.position = Position.Absolute;
                element.style.left = (i % fan.PerRow) * fan.Strip;
                // A gentle arc, as a hand is held: cards tilt away from the middle and sit lower.
                var offset = (i % fan.PerRow) - (inRow - 1) / 2f;
                var spread = Math.Min(2.5f, 20f / Math.Max(inRow, 1));
                element.style.rotate = new Rotate(offset * spread);
                element.style.top = Math.Min(offset * offset * spread * 0.9f, ArcDrop);

                element.RegisterCallback<PointerDownEvent>(evt =>
                {
                    _pressed = element;
                    _pressY = evt.position.y;
                    element.AddToClassList("card--pressed");
                    Touched?.Invoke();
                });
                element.RegisterCallback<PointerUpEvent>(evt => OnUp(element, evt.position.y));
                // The screen reader names the card and a double tap plays it, or says why not (GDD 27).
                var spoken = _myTurn && !legal ? Accessibility.Speech.CannotPlay(card) : Accessibility.Speech.Card(card);
                Accessibility.Accessible.Set(element, spoken, UnityEngine.Accessibility.AccessibilityRole.Button, () => Activate(card));
                element.RegisterCallback<PointerLeaveEvent>(_ => element.RemoveFromClassList("card--pressed"));
                _cards.Add(element);
                row!.Add(element);
            }

            Stack();
        }

        /// <summary>A card's height over its width, as the stylesheet draws it.</summary>
        private const float CardAspect = 274f / 196f;

        /// <summary>How far the ends of the fan sit below its middle.</summary>
        private const float ArcDrop = 40f;

        /// <summary>
        /// Playable cards are drawn in front of the rest, the raised one in front of all, each keeping its
        /// place on the fan; the screen reader still reads the row left to right (ScreenReaderTree).
        /// </summary>
        private void Stack()
        {
            foreach (var element in _cards)
            {
                if (element.ClassListContains("card--legal"))
                {
                    element.BringToFront();
                }
            }

            foreach (var element in _cards)
            {
                if (element.ClassListContains("card--raised"))
                {
                    element.BringToFront();
                }
            }
        }

        private void OnUp(CardElement element, float y)
        {
            var card = element.Card;
            var flick = _pressed != null && _pressY - y > FlickPixels;
            var dragged = _pressed != null && _pressed != element;
            _pressed?.RemoveFromClassList("card--pressed");
            element.RemoveFromClassList("card--pressed");
            _pressed = null;
            Hover(null);
            if (!_myTurn || !_legal(card))
            {
                Refused?.Invoke(card);
                return;
            }

            if (flick || OneTap || (!dragged && card == _raised))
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

            Stack();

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

        private void OnMove(PointerMoveEvent evt)
        {
            if (_pressed == null)
            {
                return;
            }

            Hover(evt.target as CardElement ?? (evt.target as VisualElement)?.GetFirstAncestorOfType<CardElement>());
        }

        private void Hover(CardElement? over)
        {
            foreach (var card in _cards)
            {
                card.EnableInClassList("card--hover", card == over);
            }
        }
    }
}
