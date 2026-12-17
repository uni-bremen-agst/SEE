using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// An antialiased rotating arc displayed while a character resource loads.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class OpeningMenuLoadingIndicator : MaskableGraphic
    {
        /// <summary>
        /// Rotates independently of gameplay time.
        /// </summary>
        private void Update()
        {
            rectTransform.Rotate(0, 0, -240 * Time.unscaledDeltaTime);
        }

        /// <summary>
        /// Builds a tapered arc with translucent inner and outer fringes.
        /// </summary>
        /// <param name="mesh">The destination UI mesh.</param>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float radius = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) * 0.5f - 1;
            for (int step = 0; step <= 64; step++)
            {
                float angle = step / 64f * Mathf.PI * 1.65f;
                Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
                for (int band = 0; band < 4; band++)
                {
                    Color tint = color;
                    tint.a *= (band == 0 || band == 3 ? 0 : 1) * Mathf.Lerp(0.1f, 1, step / 64f);
                    float distance = radius - (band == 0 ? 0 : band == 1 ? 1 : band == 2 ? 4 : 5);
                    mesh.AddVert(rectTransform.rect.center + direction * distance, tint, Vector2.zero);
                }
                if (step > 0)
                {
                    int current = step * 4;
                    for (int band = 0; band < 3; band++)
                    {
                        mesh.AddTriangle(current + band - 4, current + band, current + band + 1);
                        mesh.AddTriangle(current + band - 4, current + band + 1, current + band - 3);
                    }
                }
            }
        }
    }
}
