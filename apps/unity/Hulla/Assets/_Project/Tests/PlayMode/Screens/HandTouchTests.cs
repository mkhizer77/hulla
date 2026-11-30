#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Hulla.Presentation.TableKit;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// Picking a card with a finger (GDD 14.4): a touch holds the card under it, a slide along the row
    /// moves the hold, letting go raises the card, a second tap or a flick up plays it.
    /// </summary>
    public sealed class HandTouchTests
    {
        private static readonly string[] Twenty =
        {
            "KS", "JS", "8S", "5S", "3S", "QH", "5H", "4H", "3H", "KC", "TC", "9C", "8C", "4C", "3C", "KD", "QD", "JD", "9D", "2D",
        };

        private GameObject _host = null!;
        private RenderTexture _texture = null!;
        private PanelSettings _settings = null!;
        private VisualElement _box = null!;
        private HandView _hand = null!;
        private readonly List<string> _played = new List<string>();
        private readonly List<string> _refused = new List<string>();

        private IEnumerator Open()
        {
            _host = new GameObject("hand-touch");
            _texture = new RenderTexture(1080, 1920, 24, RenderTextureFormat.ARGB32);
            _settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset"));
            _settings.targetTexture = _texture;
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _settings.scale = 1;
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _settings;
            yield return null;
            var root = document.rootVisualElement;
            root.style.width = 1080;
            root.style.height = 1920;
            _box = new VisualElement();
            root.Add(_box);
            _hand = new HandView(_box);
            _played.Clear();
            _refused.Clear();
            _hand.Played += _played.Add;
            _hand.Refused += _refused.Add;
            _hand.Show(Twenty, card => card[1] == 'H', true);
            yield return null;
            yield return null;
        }

        [TearDown]
        public void Close()
        {
            Object.Destroy(_host);
            Object.Destroy(_settings);
            _texture.Release();
            Object.Destroy(_texture);
        }

        /// <summary>The middle of a card's index strip, in panel space.</summary>
        private Vector2 IndexOf(string card)
        {
            var slot = _hand.Layout.Slots[System.Array.IndexOf(Twenty, card)];
            var fan = _box.Q(className: "hand__fan");
            return fan.LocalToWorld(new Vector2(slot.X + slot.Visible / 2f, slot.Y + 40f));
        }

        private void Send(EventType type, Vector2 at)
        {
            var system = new Event { type = type, mousePosition = at, button = 0 };
            EventBase pointer = type == EventType.MouseDown ? PointerDownEvent.GetPooled(system)
                : type == EventType.MouseUp ? PointerUpEvent.GetPooled(system)
                : (EventBase)PointerMoveEvent.GetPooled(system);
            using (pointer)
            {
                pointer.target = _box;
                _box.SendEvent(pointer);
            }
        }

        private void Tap(Vector2 at)
        {
            Send(EventType.MouseDown, at);
            Send(EventType.MouseUp, at);
        }

        private CardElement Element(string card) => _box.Query<CardElement>().ToList().First(c => c.Card == card);

        [UnityTest]
        public IEnumerator ATouchHoldsTheCardInFrontAndLettingGoRaisesIt()
        {
            yield return Open();
            Assert.Greater(_hand.Layout.Rows, 1, "twenty cards take more than one row");
            Send(EventType.MouseDown, IndexOf("5H"));
            Assert.AreEqual("5H", _hand.Held);
            Assert.IsTrue(Element("5H").ClassListContains(HandView.HeldClass));
            Assert.AreSame(Element("5H"), _box.Query<CardElement>().ToList().Last(), "the held card is in front of every other");
            Send(EventType.MouseUp, IndexOf("5H"));
            Assert.IsNull(_hand.Held);
            Assert.AreEqual("5H", _hand.Raised);
            CollectionAssert.IsEmpty(_played, "the first tap only raises");
            CollectionAssert.AreEqual(Twenty, _box.Query<CardElement>().ToList().Select(c => c.Card).ToList(), "the cards are back in their order");
            Tap(IndexOf("5H"));
            CollectionAssert.AreEqual(new[] { "5H" }, _played, "the second tap plays");
        }

        [UnityTest]
        public IEnumerator SlidingAlongTheRowMovesTheHoldAndLettingGoRaisesTheCardUnderTheFinger()
        {
            yield return Open();
            Tap(IndexOf("4H"));
            Assert.AreEqual("4H", _hand.Raised);
            Send(EventType.MouseDown, IndexOf("QH"));
            var strip = _hand.Layout.Strip;
            Assert.Less(strip, HandLayout.TouchTarget, "the strips are narrower than 48 dp");
            Send(EventType.MouseMove, IndexOf("QH") + new Vector2(strip / 2f + 8f, 0f));
            Assert.AreEqual("QH", _hand.Held, "the card keeps the finger a little past its edge, 48 dp in all");
            Send(EventType.MouseMove, IndexOf("5H") + new Vector2(strip / 2f - 4f, 0f));
            Assert.AreEqual("5H", _hand.Held);
            Send(EventType.MouseMove, IndexOf("4H"));
            Assert.AreEqual("4H", _hand.Held);
            Send(EventType.MouseUp, IndexOf("4H"));
            Assert.AreEqual("4H", _hand.Raised);
            CollectionAssert.IsEmpty(_played, "a slide onto the raised card is not a second tap");
        }

        [UnityTest]
        public IEnumerator AFlickUpPlaysAndASlideUpThroughTheBackRowStaysOnTheCard()
        {
            yield return Open();
            // A legal card in a front row would be the usual flick; any row behaves the same.
            var at = IndexOf("3H");
            Send(EventType.MouseDown, at);
            Send(EventType.MouseMove, at + new Vector2(0f, -HandView.FlickPixels - 30f));
            Assert.AreEqual("3H", _hand.Held, "moving up does not change the card");
            Send(EventType.MouseUp, at + new Vector2(0f, -HandView.FlickPixels - 30f));
            CollectionAssert.AreEqual(new[] { "3H" }, _played);
        }

        [UnityTest]
        public IEnumerator ACardThatCannotBePlayedIsRefusedAndOneTapPlaysOnTheFirstRelease()
        {
            yield return Open();
            Tap(IndexOf("KD"));
            CollectionAssert.AreEqual(new[] { "KD" }, _refused);
            Assert.IsNull(_hand.Raised);
            _hand.OneTap = true;
            Tap(IndexOf("QH"));
            CollectionAssert.AreEqual(new[] { "QH" }, _played);
        }

        [UnityTest]
        public IEnumerator ARedrawUnderTheFingerKeepsTheHoldWhileTheCardIsStillThere()
        {
            yield return Open();
            Send(EventType.MouseDown, IndexOf("QH"));
            _hand.Show(Twenty, card => card[1] == 'H', true);
            Assert.AreEqual("QH", _hand.Held);
            Assert.IsTrue(Element("QH").ClassListContains(HandView.HeldClass));
            _hand.Show(Twenty.Where(card => card != "QH").ToList(), card => card[1] == 'H', true);
            Assert.IsNull(_hand.Held, "the card left the hand");
            Send(EventType.MouseUp, IndexOf("5H"));
            CollectionAssert.IsEmpty(_played);
            Assert.IsNull(_hand.Raised);
        }
    }
}
#endif
