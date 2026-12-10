using NUnit.Framework;
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SEEEditor
{
    /// <summary>Checks texture import settings without modifying existing avatar assets.</summary>
    internal class TestPrepareCCForSEE
    {
        /// <summary>Enables streaming for referenced textures while preserving non-mipmapped and unrelated assets.</summary>
        [Test]
        public void EnablesStreamingForAvatarTextures()
        {
            string folder = "Assets/SEETextureStreamingTest" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            GameObject avatar = new("Texture streaming test avatar");
            Material material = null;
            Material noMipMaterial = null;
            Texture2D generated = null;
            try
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                Assert.That(shader, Is.Not.Null);
                material = new(shader);
                noMipMaterial = new(shader);
                generated = new(2, 2);
                Texture2D texture = ImportTexture(folder + "/Used.png", true);
                Texture2D noMips = ImportTexture(folder + "/NoMipmaps.png", false);
                Texture2D unrelated = ImportTexture(folder + "/Unrelated.png", true);
                string path = AssetDatabase.GetAssetPath(texture);
                string guid = AssetDatabase.AssetPathToGUID(path);
                byte[] image = File.ReadAllBytes(path);
                material.SetTexture("_BaseMap", texture);
                material.SetTexture("_BumpMap", generated);
                noMipMaterial.SetTexture("_BaseMap", noMips);
                GameObject child = new("Inactive renderer");
                child.transform.SetParent(avatar.transform);
                child.AddComponent<MeshRenderer>().sharedMaterials = new[] { material, null, material, noMipMaterial };
                child.SetActive(false);

                MethodInfo prepare = typeof(PrepareCCForSEE).GetMethod("PrepareTextureStreaming",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(prepare, Is.Not.Null, "Avatar preparation must configure texture streaming.");
                prepare.Invoke(null, new object[] { avatar });

                Assert.That(((TextureImporter)AssetImporter.GetAtPath(path)).streamingMipmaps, Is.True);
                Assert.That(File.ReadAllText(path + ".meta"), Does.Contain("streamingMipmaps: 1"));
                Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(image));
                TextureImporter noMipImporter = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(noMips));
                Assert.That(noMipImporter.mipmapEnabled, Is.False);
                Assert.That(noMipImporter.streamingMipmaps, Is.False);
                Assert.That(((TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(unrelated))).streamingMipmaps,
                            Is.False);

                string metadata = File.ReadAllText(path + ".meta");
                prepare.Invoke(null, new object[] { avatar });
                Assert.That(File.ReadAllText(path + ".meta"), Is.EqualTo(metadata));
            }
            finally
            {
                Object.DestroyImmediate(avatar);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(noMipMaterial);
                Object.DestroyImmediate(generated);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        /// <summary>Creates a temporary imported image with explicitly controlled mipmap settings.</summary>
        /// <param name="path">Asset path for the temporary PNG.</param>
        /// <param name="mipmaps">Whether the texture should have mipmaps.</param>
        /// <returns>The imported texture asset.</returns>
        private static Texture2D ImportTexture(string path, bool mipmaps)
        {
            Texture2D image = new(2, 2);
            try
            {
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                Object.DestroyImmediate(image);
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.mipmapEnabled = mipmaps;
            importer.streamingMipmaps = false;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
