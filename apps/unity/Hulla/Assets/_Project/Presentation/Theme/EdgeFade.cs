using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Theme
{
    /// <summary>
    /// A soft fade over the right end of a sideways-scrolling row (category chips, rulebook topics), from
    /// clear to the element's colour, so a cut-off chip reads as "more this way" (UI audit, 1 Dec).
    /// It sits on the ScrollView itself, not in its content, so it stays put while the row scrolls.
    /// </summary>
    public sealed class EdgeFade : VisualElement
    {
        public const string ClassName = "edge-fade";

        public EdgeFade()
        {
            AddToClassList(ClassName);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<CustomStyleResolvedEvent>(_ => MarkDirtyRepaint());
        }

        /// <summary>Puts a fade on the right end of the row, once.</summary>
        public static void On(ScrollView row)
        {
            if (row.Q<EdgeFade>() == null)
            {
                row.hierarchy.Add(new EdgeFade());
            }
        }

        private void Draw(MeshGenerationContext context)
        {
            var rect = contentRect;
            if (rect.width <= 0f || rect.height <= 0f)
            {
                return;
            }

            var solid = resolvedStyle.color;
            var clear = new Color(solid.r, solid.g, solid.b, 0f);
            var mesh = context.Allocate(4, 6);
            mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMin, rect.yMin, Vertex.nearZ), tint = clear });
            mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMax, rect.yMin, Vertex.nearZ), tint = solid });
            mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMax, rect.yMax, Vertex.nearZ), tint = solid });
            mesh.SetNextVertex(new Vertex { position = new Vector3(rect.xMin, rect.yMax, Vertex.nearZ), tint = clear });
            mesh.SetNextIndex(0);
            mesh.SetNextIndex(1);
            mesh.SetNextIndex(2);
            mesh.SetNextIndex(0);
            mesh.SetNextIndex(2);
            mesh.SetNextIndex(3);
        }
    }
}
