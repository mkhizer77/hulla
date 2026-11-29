using System;
using Hulla.Application.Settings;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Theme
{
    /// <summary>
    /// Wind in the festival scene behind Home: the painted kites drift and rock slowly on their
    /// strings, and the little flags along each string flutter. Nothing is redrawn as art: each kite
    /// and each string of flags is a patch of the scene's own picture laid over it as a grid, and the
    /// grid's points move a few pixels with time. A patch's edge never moves, so it meets the still
    /// picture around it without a seam. Takes no touch, and stands still under reduce motion.
    /// </summary>
    public sealed class SceneWind : VisualElement
    {
        public const string ElementName = "scene-wind";

        /// <summary>The scene's picture is 1536 × 2752; the patches below are measured on it.</summary>
        public const float SceneWidth = 1536f;
        public const float SceneHeight = 2752f;

        private const long StepMs = 33;

        /// <summary>A kite in the sky: its middle, how far the patch reaches, and how slowly it moves.</summary>
        public readonly struct Kite
        {
            public Kite(float x, float y, float reach, float period, float phase)
            {
                Centre = new Vector2(x, y);
                Reach = reach;
                Period = period;
                Phase = phase;
            }

            public Vector2 Centre { get; }

            public float Reach { get; }

            public float Period { get; }

            public float Phase { get; }
        }

        /// <summary>A string of flags: the string's line from left to right and how far the flags hang.</summary>
        public readonly struct Bunting
        {
            public Bunting(Vector2[] line, float drop, float phase)
            {
                Line = line;
                Drop = drop;
                Phase = phase;
            }

            public Vector2[] Line { get; }

            public float Drop { get; }

            public float Phase { get; }
        }

        public static readonly Kite[] Kites =
        {
            new Kite(124f, 440f, 230f, 9.5f, 0.0f),
            new Kite(1409f, 385f, 220f, 11f, 1.7f),
            new Kite(151f, 840f, 150f, 8.2f, 3.1f),
            new Kite(77f, 1032f, 125f, 7.4f, 4.4f),
            new Kite(446f, 1032f, 135f, 8.8f, 2.3f),
            new Kite(1082f, 1040f, 125f, 7.9f, 5.2f),
            new Kite(1431f, 812f, 160f, 10.2f, 0.9f),
            new Kite(1459f, 1219f, 130f, 8.5f, 3.8f),
        };

        public static readonly Bunting[] Buntings =
        {
            new Bunting(new[] { new Vector2(300f, 1729f), new Vector2(547f, 1766f), new Vector2(708f, 1774f), new Vector2(992f, 1735f), new Vector2(1301f, 1617f) }, 80f, 0f),
            new Bunting(new[] { new Vector2(173f, 1375f), new Vector2(371f, 1423f) }, 30f, 1.3f),
            new Bunting(new[] { new Vector2(1143f, 1388f), new Vector2(1376f, 1320f) }, 30f, 2.6f),
            new Bunting(new[] { new Vector2(1301f, 1617f), new Vector2(1536f, 1795f) }, 90f, 0.7f),
        };

        private float _time;

        public SceneWind(bool reduceMotion)
        {
            name = ElementName;
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0;
            style.top = 0;
            style.right = 0;
            style.bottom = 0;
            Animated = !reduceMotion;
            generateVisualContent += Draw;
            if (Animated)
            {
                schedule.Execute(state => Advance(Math.Min(0.1f, state.deltaTime / 1000f))).Every(StepMs);
            }
        }

        /// <summary>False under reduce motion: the scene is then the still picture.</summary>
        public bool Animated { get; }

        public float Time => _time;

        /// <summary>Scales every movement; 0 lays the patches exactly over the still picture (a test's check of the placing).</summary>
        public float Strength { get; set; } = 1f;

        /// <summary>
        /// Puts the wind behind everything else on <paramref name="root"/> when it shows the festival
        /// scene in the Basant look, and takes it away otherwise.
        /// </summary>
        public static void Set(VisualElement root, BackdropKind kind, TableSkin skin, bool reduceMotion)
        {
            var existing = root.Q<SceneWind>(ElementName);
            var wanted = kind == BackdropKind.Festival && skin == TableSkin.Basant && !reduceMotion;
            if (!wanted)
            {
                existing?.RemoveFromHierarchy();
                return;
            }

            if (existing != null && existing.parent == root)
            {
                existing.SendToBack();
                return;
            }

            existing?.RemoveFromHierarchy();
            root.Insert(0, new SceneWind(false));
        }

        /// <summary>Moves time on; the scheduler calls it, tests may too.</summary>
        public void Advance(float seconds)
        {
            _time += seconds;
            MarkDirtyRepaint();
        }

        /// <summary>How far the scene's point <paramref name="point"/> has moved at <paramref name="time"/> for one kite, in scene pixels.</summary>
        public static Vector2 KiteOffset(Kite kite, Vector2 point, float time)
        {
            var from = point - kite.Centre;
            var distance = from.magnitude / kite.Reach;
            if (distance >= 1f)
            {
                return Vector2.zero;
            }

            var weight = (1f - distance * distance) * (1f - distance * distance);
            var turn = 2f * Mathf.PI / kite.Period;
            var drift = new Vector2(
                0.075f * kite.Reach * Mathf.Sin(time * turn + kite.Phase),
                0.05f * kite.Reach * Mathf.Sin(time * turn / 1.3f + kite.Phase * 1.9f));
            var angle = 3.5f * Mathf.Deg2Rad * Mathf.Sin(time * turn / 1.7f + kite.Phase * 0.7f);
            var cos = Mathf.Cos(angle);
            var sin = Mathf.Sin(angle);
            var rocked = new Vector2(from.x * cos - from.y * sin, from.x * sin + from.y * cos);
            return weight * (drift + rocked - from);
        }

        /// <summary>The same for a string of flags: nothing moves on or above the string, the tips move most.</summary>
        public static Vector2 BuntingOffset(Bunting bunting, Vector2 point, float time)
        {
            var line = bunting.Line;
            var first = line[0];
            var last = line[line.Length - 1];
            if (point.x <= first.x || point.x >= last.x)
            {
                return Vector2.zero;
            }

            var stringY = first.y;
            for (var i = 1; i < line.Length; i++)
            {
                if (point.x <= line[i].x)
                {
                    var along = (point.x - line[i - 1].x) / (line[i].x - line[i - 1].x);
                    stringY = Mathf.Lerp(line[i - 1].y, line[i].y, along);
                    break;
                }
            }

            var down = (point.y - stringY) / bunting.Drop;
            if (down <= 0f || down >= 1.5f)
            {
                return Vector2.zero;
            }

            var weight = down < 1f ? down * down * (3f - 2f * down) : (1f - (down - 1f) * 2f) * (1f - (down - 1f) * 2f);
            // The ends of the string are tied: the flutter fades out towards them.
            var ends = Mathf.Min(point.x - first.x, last.x - point.x) / 60f;
            weight *= Mathf.Clamp01(ends);
            var gust = 0.65f + 0.35f * Mathf.Sin(time * 2f * Mathf.PI / 9f + bunting.Phase);
            var wave = time * 2f * Mathf.PI / 2.4f - point.x * (2f * Mathf.PI / 420f) + bunting.Phase;
            var swing = 0.2f * bunting.Drop * gust * weight;
            return new Vector2(swing * Mathf.Sin(wave), 0.3f * swing * Mathf.Sin(wave * 2f + 1f));
        }

        private void Draw(MeshGenerationContext context)
        {
            var host = parent;
            if (host == null)
            {
                return;
            }

            var background = host.resolvedStyle.backgroundImage;
            Texture? texture = background.texture;
            if (texture == null && background.sprite != null)
            {
                texture = background.sprite.texture;
            }

            if (texture == null && background.renderTexture != null)
            {
                texture = background.renderTexture;
            }

            var box = contentRect;
            if (texture == null || box.width <= 0f || box.height <= 0f)
            {
                return;
            }

            // The scene is drawn scale-and-crop from the middle (Basant.uss): the same placing here.
            var scale = Mathf.Max(box.width / SceneWidth, box.height / SceneHeight);
            var origin = new Vector2((box.width - SceneWidth * scale) / 2f, (box.height - SceneHeight * scale) / 2f);
            foreach (var kite in Kites)
            {
                var k = kite;
                var area = new Rect(k.Centre.x - k.Reach, k.Centre.y - k.Reach, 2f * k.Reach, 2f * k.Reach);
                Patch(context, texture, area, k.Reach / 8f, scale, origin, point => Strength * KiteOffset(k, point, _time));
            }

            foreach (var bunting in Buntings)
            {
                var b = bunting;
                var top = float.MaxValue;
                var bottom = float.MinValue;
                foreach (var point in b.Line)
                {
                    top = Mathf.Min(top, point.y);
                    bottom = Mathf.Max(bottom, point.y);
                }

                var left = b.Line[0].x;
                var right = b.Line[b.Line.Length - 1].x;
                var area = new Rect(left, top, right - left, bottom - top + 1.5f * b.Drop);
                Patch(context, texture, area, Mathf.Max(8f, b.Drop / 5f), scale, origin, point => Strength * BuntingOffset(b, point, _time));
            }
        }

        private static void Patch(MeshGenerationContext context, Texture texture, Rect area, float cell, float scale, Vector2 origin, Func<Vector2, Vector2> offset)
        {
            area = Rect.MinMaxRect(Mathf.Max(0f, area.xMin), Mathf.Max(0f, area.yMin), Mathf.Min(SceneWidth, area.xMax), Mathf.Min(SceneHeight, area.yMax));
            if (area.width <= 0f || area.height <= 0f)
            {
                return;
            }

            var columns = Mathf.Max(1, Mathf.CeilToInt(area.width / cell));
            var rows = Mathf.Max(1, Mathf.CeilToInt(area.height / cell));
            var mesh = context.Allocate((columns + 1) * (rows + 1), columns * rows * 6, texture);
            var region = mesh.uvRegion;
            for (var row = 0; row <= rows; row++)
            {
                for (var column = 0; column <= columns; column++)
                {
                    var point = new Vector2(area.xMin + area.width * column / columns, area.yMin + area.height * row / rows);
                    // The rim of a patch stays put, also where the scene's own edge cuts it short.
                    var rim = row == 0 || column == 0 || row == rows || column == columns;
                    var moved = rim ? point : point + offset(point);
                    var uv = new Vector2(point.x / SceneWidth, 1f - point.y / SceneHeight);
                    mesh.SetNextVertex(new Vertex
                    {
                        position = new Vector3(origin.x + moved.x * scale, origin.y + moved.y * scale, Vertex.nearZ),
                        tint = Color.white,
                        uv = new Vector2(region.xMin + uv.x * region.width, region.yMin + uv.y * region.height),
                    });
                }
            }

            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var a = row * (columns + 1) + column;
                    var b = a + 1;
                    var c = a + columns + 1;
                    var d = c + 1;
                    mesh.SetNextIndex((ushort)a);
                    mesh.SetNextIndex((ushort)b);
                    mesh.SetNextIndex((ushort)c);
                    mesh.SetNextIndex((ushort)b);
                    mesh.SetNextIndex((ushort)d);
                    mesh.SetNextIndex((ushort)c);
                }
            }
        }
    }
}
