using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// A stand-in pipeline asset for `PipelineOps.Apply`: a property with a setter, a setting with no setter whose field is
    /// not `m_` + its name (URP's `supportsSoftShadows` / `m_SoftShadowsSupported`), and a field with no property.
    /// </summary>
    public class PipelineSettingsFixture : ScriptableObject
    {
        [SerializeField] private float m_RenderScale = 1f;
        [SerializeField] private bool m_SoftShadowsSupported;
        [SerializeField] private int m_DefaultRendererIndex;

        public float renderScale
        {
            get => m_RenderScale;
            set => m_RenderScale = value;
        }

        public bool supportsSoftShadows => m_SoftShadowsSupported;

        public int defaultRendererIndex => m_DefaultRendererIndex;
    }
}
