using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`tex create|create-sprite|modify|delete|apply-pattern|apply-gradient|apply-noise|set-import-settings`.</summary>
    public class TextureOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        private string Make(string name, int size = 4)
        {
            var path = $"{TempFolder}/{name}.png";
            var result = TextureOps.Create(P($"{{\"path\":\"{path}\",\"width\":{size},\"height\":{size}}}"));
            Assert.IsTrue(result.IsSuccess, result.Error);
            return path;
        }

        [Test]
        public void CreateWritesAPngOfTheRequestedSize()
        {
            var path = $"{TempFolder}/Made.png";

            var result = TextureOps.Create(P($"{{\"path\":\"{path}\",\"width\":4,\"height\":2,\"fillColor\":[1,0,0,1]}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(4, (int)result.Data["width"]);
            Assert.AreEqual(2, (int)result.Data["height"]);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.AreEqual(4, texture.width);
        }

        [Test]
        public void CreateRefusesSizesBeyondTheHardLimit()
        {
            var result = TextureOps.Create(P($"{{\"path\":\"{TempFolder}/Huge.png\",\"width\":{TextureOps.HardLimit + 1},\"height\":4}}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.IsFalse(File.Exists($"{TempFolder}/Huge.png"));
        }

        [Test]
        public void CreateSpriteMakesASprite()
        {
            var path = $"{TempFolder}/Sprite.png";

            var result = TextureOps.CreateSprite(P($"{{\"path\":\"{path}\",\"width\":4,\"height\":4}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(TextureImporterType.Sprite, ((TextureImporter)AssetImporter.GetAtPath(path)).textureType);
        }

        [Test]
        public void ApplyPatternPaintsTheRequestedPattern()
        {
            var path = $"{TempFolder}/Pattern.png";

            var result = TextureOps.ApplyPattern(P($"{{\"path\":\"{path}\",\"width\":8,\"height\":8,\"pattern\":\"checkerboard\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsTrue(File.Exists(path));
        }

        [Test]
        public void ModifySetsAPixelRegion()
        {
            var path = Make("Modify");

            var result = TextureOps.Modify(P($"{{\"path\":\"{path}\",\"setPixels\":{{\"x\":0,\"y\":0,\"width\":2,\"height\":2,\"color\":[0,0,255,255]}}}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            StringAssert.StartsWith("Texture modified", result.Message);
            var texture = new Texture2D(2, 2);
            texture.LoadImage(File.ReadAllBytes(path));
            Assert.AreEqual(Color.blue, texture.GetPixel(0, 0));
            Object.DestroyImmediate(texture);
        }

        [Test]
        public void ModifyOfAMissingTextureFails()
        {
            var result = TextureOps.Modify(P($"{{\"path\":\"{TempFolder}/None.png\"}}"));

            StringAssert.StartsWith("Texture not found", result.Error);
        }

        [Test]
        public void ApplyGradientAndNoiseRewriteTheFile()
        {
            var path = Make("Fx", 8);

            var gradient = TextureOps.ApplyGradient(P($"{{\"path\":\"{path}\",\"width\":8,\"height\":8}}"));
            var noise = TextureOps.ApplyNoise(P($"{{\"path\":\"{path}\",\"width\":8,\"height\":8}}"));

            Assert.IsTrue(gradient.IsSuccess, gradient.Error);
            Assert.IsTrue(noise.IsSuccess, noise.Error);
        }

        [Test]
        public void SetImportSettingsCanTurnATextureIntoASprite()
        {
            var path = Make("ToSprite");

            var result = TextureOps.SetImportSettings(P($"{{\"path\":\"{path}\",\"as_sprite\":true}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(TextureImporterType.Sprite, ((TextureImporter)AssetImporter.GetAtPath(path)).textureType);
        }

        [Test]
        public void SetImportSettingsAppliesNamedImporterProperties()
        {
            var path = Make("Imp");

            var result = TextureOps.SetImportSettings(P($"{{\"path\":\"{path}\",\"import_settings\":{{\"filterMode\":\"Point\"}}}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(FilterMode.Point, ((TextureImporter)AssetImporter.GetAtPath(path)).filterMode);
        }

        [Test]
        public void DeleteRemovesTheTexture()
        {
            var path = Make("Gone");

            var result = TextureOps.Delete(P($"{{\"path\":\"{path}\"}}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.IsFalse(File.Exists(path));
        }
    }
}
