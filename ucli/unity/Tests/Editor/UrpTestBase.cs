using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Tests
{
    /// <summary>
    /// A disposable copy of the project's URP pipeline asset (with its own copy of the default renderer data), made in the scratch
    /// folder and made current for the test, so a test that edits "the active pipeline asset" or "the renderer's features" never
    /// touches the project's shipped assets. The quality level's pipeline is put back afterwards. Every test is gated with Assume:
    /// it is inconclusive in a project that does not run URP (atlantis is Built-in; DailyCooking runs URP 17.6).
    /// </summary>
    public abstract class UrpTestBase : TempAssetTestBase
    {
        private RenderPipelineAsset _original;
        private bool _swapped;

        protected RenderPipelineAsset Pipeline { get; private set; }

        protected ScriptableObject Renderer { get; private set; }

        [SetUp]
        public void SwitchToADisposableUrpPipeline()
        {
            Assume.That(OptionalPackage.IsInstalled(RenderPipelines.UniversalPackage), Is.True, "URP is not installed in this project");
            var current = GraphicsSettings.currentRenderPipeline;
            Assume.That(current, Is.Not.Null, "the project runs the Built-in pipeline");
            Assume.That(RenderPipelines.Active, Is.EqualTo(PipelineKind.Universal), "the project does not run URP");

            ScriptableObject rendererClone;
            using (var source = new SerializedObject(current))
            {
                var list = source.FindProperty("m_RendererDataList");
                var index = source.FindProperty("m_DefaultRendererIndex").intValue;
                var renderer = list.GetArrayElementAtIndex(index).objectReferenceValue as ScriptableObject;
                Assume.That(renderer, Is.Not.Null, "the URP asset has no default renderer");
                rendererClone = Object.Instantiate(renderer);
            }
            AssetDatabase.CreateAsset(rendererClone, TempFolder + "/UcliRenderer.asset");

            var pipelineClone = Object.Instantiate(current);
            AssetDatabase.CreateAsset(pipelineClone, TempFolder + "/UcliPipeline.asset");
            using (var copy = new SerializedObject(pipelineClone))
            {
                copy.FindProperty("m_RendererDataList").GetArrayElementAtIndex(0).objectReferenceValue = rendererClone;
                copy.FindProperty("m_DefaultRendererIndex").intValue = 0;
                copy.ApplyModifiedPropertiesWithoutUndo();
            }

            _original = QualitySettings.renderPipeline;
            QualitySettings.renderPipeline = pipelineClone;
            _swapped = true;
            Pipeline = pipelineClone;
            Renderer = rendererClone;
        }

        [TearDown]
        public void RestoreTheProjectsPipeline()
        {
            if (!_swapped) return;
            QualitySettings.renderPipeline = _original;
            _swapped = false;
        }
    }
}
