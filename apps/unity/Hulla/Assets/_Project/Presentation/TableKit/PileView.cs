using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The open trick (GDD 14.3, 14.5, 14.6): cards fan in, and a card added to the trick slides from
    /// the seat that played it (220 ms); with reduce-motion it fades in instead. Only the new card is
    /// added, so a redraw never restarts a flight. When the trick resolves the cards leave 40 ms apart:
    /// to the picker's badge, into the slots the picker's own hand made for them, or to the discard.
    /// </summary>
    public sealed class PileView
    {
        /// <summary>Where a resolved trick goes.</summary>
        public enum Flight
        {
            /// <summary>Shrinks into an opponent's badge.</summary>
            Pickup,

            /// <summary>Glides at full size into the player's hand, each card to its own slot.</summary>
            SlotIn,

            /// <summary>Shrinks into the discard stack.</summary>
            Discard,
        }

        public const int StaggerMs = 70;
        public const int PickupMs = 460;

        private readonly VisualElement _pile;
        private readonly List<string> _shown = new List<string>();
        private bool _shownFaded;
        private bool _leaving;

        public PileView(VisualElement pile)
        {
            _pile = pile;
        }

        public bool ReduceMotion { get; set; }

        /// <summary>
        /// Where each seat's badge is, in panel space, or null for the player's own seat. When set, every
        /// card lands in front of the seat that played it, so the trick shows who played what (playtest,
        /// 30 Nov: in a fan at the centre nobody could tell); unset keeps the fan.
        /// </summary>
        public Func<long, Rect?>? SeatBadge { get; set; }

        /// <summary>How far a card sits from the centre toward its player.</summary>
        public const float Reach = 96f;

        /// <summary>The size of a card in the trick (.card in the theme).</summary>
        public const float CardWidth = 150f;
        public const float CardHeight = 210f;

        /// <summary>The offset from the centre toward the seat that played: down for the player's own card.</summary>
        public Vector2 OffsetFor(long seat)
        {
            var pile = _pile.worldBound;
            var badge = SeatBadge?.Invoke(seat);
            if (badge == null || float.IsNaN(pile.width))
            {
                return new Vector2(0f, Reach);
            }

            var toward = badge.Value.center - pile.center;
            if (toward.sqrMagnitude < 1f)
            {
                return Vector2.zero;
            }

            toward.Normalize();
            // A little wider than tall: side seats sit further out than the top one on a portrait table.
            return new Vector2(toward.x * Reach * 1.25f, toward.y * Reach);
        }

        /// <summary>Raised with the card as it lands at the end of a flight.</summary>
        public event Action<string>? CardArrived;

        /// <param name="origin">Where each card comes from, in panel space, or null for no flight.</param>
        public void Show(IReadOnlyList<(string Card, string Owner, long Seat)> plays, bool faded, Func<long, Rect?> origin)
        {
            if (_leaving)
            {
                // The last trick is on its way to the picker; the next trick starts from an empty pile.
                if (faded)
                {
                    return;
                }

                _pile.Clear();
                _shown.Clear();
                _leaving = false;
            }

            var extends = !faded && !_shownFaded && plays.Count == _shown.Count + 1;
            for (var i = 0; extends && i < _shown.Count; i++)
            {
                extends = _shown[i] == plays[i].Card;
            }

            var same = plays.Count == _shown.Count && faded == _shownFaded;
            for (var i = 0; same && i < _shown.Count; i++)
            {
                same = _shown[i] == plays[i].Card;
            }

            if (same)
            {
                return;
            }

            if (!extends)
            {
                _pile.Clear();
                _shown.Clear();
                foreach (var play in plays)
                {
                    Add(play, faded, null);
                }
            }
            else
            {
                var last = plays[plays.Count - 1];
                Add(last, false, origin(last.Seat));
            }

            _shownFaded = faded;
        }

        /// <summary>
        /// The trick leaves (GDD 14.6): the cards lift and fly one after another, each raising
        /// <see cref="CardArrived"/> as it lands. <paramref name="targetOf"/> gives a card its own
        /// destination (a slot in the hand), <paramref name="fallback"/> serves the rest. With
        /// reduce-motion they fade. The pile then stays empty until the next trick draws.
        /// Only the trick that ended leaves: when the next lead already sits on the pile (it can come
        /// within a second, a lone card playing itself), that card stays where everyone can see it and
        /// the ended trick's cards count as landed at once (playtest, 10 Dec).
        /// </summary>
        public void FlyTo(Flight flight, Func<string, Rect?> targetOf, Rect fallback, IReadOnlyList<string> trick)
        {
            if (!_shownFaded || _pile.childCount == 0)
            {
                foreach (var gone in trick)
                {
                    CardArrived?.Invoke(gone);
                }

                return;
            }

            _leaving = true;
            var index = 0;
            foreach (var slot in _pile.Children())
            {
                var delay = index * StaggerMs;
                index++;
                var card = slot;
                var face = slot.Q<CardElement>();
                var id = face?.Card ?? "";
                if (ReduceMotion)
                {
                    card.schedule.Execute(() =>
                    {
                        card.AddToClassList("pile__slot--gone");
                        CardArrived?.Invoke(id);
                    }).StartingIn(delay);
                    continue;
                }

                card.schedule.Execute(() =>
                {
                    var target = targetOf(id) ?? fallback;
                    var from = face?.worldBound ?? card.worldBound;
                    var delta = target.center - from.center;
                    card.Q<Label>(className: "pile__owner")?.RemoveFromHierarchy();
                    if (flight == Flight.SlotIn)
                    {
                        // The card keeps its size and straightens as it settles into the fan.
                        card.AddToClassList("pile__slot--slot-in");
                        card.style.rotate = new Rotate(0f);
                    }
                    else
                    {
                        // Down to the size of the discard stack's cards, or into the picker's badge.
                        card.AddToClassList("pile__slot--pickup");
                        var shrink = flight == Flight.Discard && from.width > 0f ? Mathf.Clamp(target.width / from.width, 0.3f, 1f) : 0.45f;
                        card.style.scale = new Scale(new Vector2(shrink, shrink));
                        card.style.rotate = new Rotate(flight == Flight.Discard ? 0f : -12f);
                    }

                    card.style.translate = new Translate(delta.x, delta.y);
                    card.style.opacity = 0f;
                }).StartingIn(delay);
                card.schedule.Execute(() => CardArrived?.Invoke(id)).StartingIn(delay + PickupMs);
            }
        }

        private void Add((string Card, string Owner, long Seat) play, bool faded, Rect? from)
        {
            _shown.Add(play.Card);
            var slot = new VisualElement();
            slot.AddToClassList("pile__slot");

            // Cards land a little askew, as on a real table; the angle depends only on the seat and
            // the position, so a redraw lays the trick out the same way.
            if (SeatBadge != null)
            {
                // In front of its player, a little askew; the centre of the pile is the table's centre.
                var offset = OffsetFor(play.Seat);
                slot.AddToClassList("pile__slot--placed");
                slot.style.position = Position.Absolute;
                slot.style.left = Length.Percent(50);
                slot.style.top = Length.Percent(50);
                slot.style.marginLeft = offset.x - CardWidth / 2f;
                slot.style.marginTop = offset.y - CardHeight / 2f;
                slot.style.rotate = new Rotate(((play.Seat * 7 + _shown.Count * 11) % 11) - 5);
            }
            else
            {
                slot.style.rotate = new Rotate(((play.Seat * 7 + _shown.Count * 11) % 17) - 8);
            }

            var card = new CardElement().Show(play.Card);
            card.EnableInClassList("card--faded", faded);
            slot.Add(card);
            var owner = new Label(play.Owner);
            owner.AddToClassList("pile__owner");
            slot.Add(owner);
            _pile.Add(slot);
            if (from == null)
            {
                return;
            }

            if (ReduceMotion)
            {
                slot.AddToClassList("pile__slot--fade-start");
                slot.schedule.Execute(() =>
                {
                    slot.AddToClassList("pile__slot--fade");
                    slot.RemoveFromClassList("pile__slot--fade-start");
                }).StartingIn(16);
                return;
            }

            // The card starts where it was (the slot it held in the hand, or the seat's badge) at that size,
            // upright, and travels to its place in the trick, turning to its angle on the way.
            var angle = slot.style.rotate.value.angle.value;
            slot.AddToClassList("pile__slot--flying");
            void Fly(GeometryChangedEvent evt)
            {
                slot.UnregisterCallback<GeometryChangedEvent>(Fly);
                var to = card.worldBound;
                var delta = from.Value.center - to.center;
                var scale = to.width > 0f ? Mathf.Clamp(from.Value.width / to.width, 0.35f, 1.4f) : 1f;
                slot.style.translate = new Translate(delta.x, delta.y);
                slot.style.scale = new Scale(new Vector2(scale, scale));
                slot.style.rotate = new Rotate(0f);
                slot.schedule.Execute(() =>
                {
                    slot.AddToClassList("pile__slot--fly");
                    slot.style.translate = new Translate(0f, 0f);
                    slot.style.scale = new Scale(Vector2.one);
                    slot.style.rotate = new Rotate(angle);
                }).StartingIn(16);
                slot.schedule.Execute(() => slot.RemoveFromClassList("pile__slot--flying")).StartingIn(360);
            }

            slot.RegisterCallback<GeometryChangedEvent>(Fly);
        }
    }
}
