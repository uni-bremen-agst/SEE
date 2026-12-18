using NUnit.Framework;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using System.Linq;
using TMPro;
using System.IO;
using SEE.Cities;
using SEE.Game;
using SEE.UserSettings;
using SEE.Utils;
using SEE.Game.Drawable;
using SEE.Game.Drawable.Configurations;
using SEE.Game.Drawable.Line;
using SEE.Game.Drawable.ValueHolders;
using SEE.Net.Actions;
using SEE.Net.Actions.Drawable;
using SEE.Extensions;
using SEE.Game.Drawable.MindMap;
using SEE.Game.Drawable.StickyNote;
using SEE.Game.Drawable.Text;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SEE.Game.Drawable.ActionHelpers;

namespace SEE.Net
{
    /// <summary>
    /// Regression tests for dedicated server startup, shutdown and restart without local player input.
    /// Also verifies drawable action processing without a local camera.
    /// </summary>
    internal class TestDedicatedServer : TestSEEGame
    {
        /// <inheritdoc/>
        protected override bool StartAsDedicatedServer => true;

        /// <summary>
        /// Verifies that a dedicated server has no local player, supports GUI queries without an event system,
        /// and releases its network state before restarting.
        /// </summary>
        /// <returns>An enumerator that runs and verifies two independent server sessions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDedicatedServerRestart()
        {
            yield return AssertServerReady();
            NetworkManager previousManager = NetworkManager.Singleton;
            ActionNetwork previousActionNetwork = Network.ActionNetworkInst;

            yield return TearDown();

            Assert.That(previousManager == null, Is.True, "The previous network manager survived teardown.");
            Assert.That(previousActionNetwork == null, Is.True, "The previous action network survived teardown.");
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True,
                        "The previous action network reference was not cleared.");
            Assert.That(Network.NetworkActionList, Is.Empty, "The previous action history was not cleared.");
            Assert.That(LocalPlayer.Instance == null, Is.True, "A local player remains after shutdown.");

            yield return SetUp();
            yield return AssertServerReady();
            Assert.That(ReferenceEquals(NetworkManager.Singleton, previousManager), Is.False);
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, previousActionNetwork), Is.False);
        }

        /// <summary>
        /// Verifies that a dedicated server processes line creation, updates and scaling without a camera.
        /// Checks that the resulting configuration retains the data required for drawable synchronization.
        /// </summary>
        /// <returns>An enumerator that waits for the server and exercises the drawable actions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDrawableActionsWithoutCamera()
        {
            yield return AssertServerReady();
            Assert.That(Camera.main == null, Is.True, "The test requires no main camera.");

            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null);
            Assert.That(surface != null, Is.True, "No initialized drawable surface was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            string parentName = GameFinder.GetDrawableSurfaceParentName(surface);
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            Vector3[] positions = { Vector3.zero, new Vector3(0.1f, 0f, 0f), new Vector3(0.1f, 0.1f, 0f) };
            LineConf configuration = new()
            {
                ID = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N"),
                Position = Vector3.zero,
                EulerAngles = Vector3.zero,
                Scale = Vector3.one,
                OrderInLayer = holder.OrderInLayer,
                AssociatedPage = holder.CurrentPage,
                RendererPositions = positions,
                OriginalStartAnchor = positions[0],
                OriginalEndAnchor = positions[2],
                Loop = true,
                ColorKind = ColorKind.Monochrome,
                PrimaryColor = Color.red,
                Thickness = 0.005f,
                LineKind = LineKind.Solid,
                Tiling = 1f,
                FillOutStatus = true,
                FillOutColor = Color.blue,
                LineCapStart = LineCapConf.CreateNone(),
                LineCapEnd = LineCapConf.CreateNone()
            };

            try
            {
                // Simulate an action requested by a remote client without starting another network process.
                DrawNetAction drawAction = new(surface.name, parentName, configuration) { Requester = 1 };
                drawAction.ExecuteOnServer();
                GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID);
                Assert.That(line != null, Is.True, "The server did not create the line.");
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);

                configuration.RendererPositions[1] = new Vector3(0.2f, 0f, 0f);
                drawAction.ExecuteOnServer();
                Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID), Is.SameAs(line));

                Vector3 scale = new(2f, 2f, 1f);
                ScaleNetAction scaleAction = new(surface.name, parentName, configuration.ID, scale) { Requester = 1 };
                scaleAction.ExecuteOnServer();

                LineConf restored = LineConf.GetLine(line);
                Assert.That(restored, Is.Not.Null);
                Assert.That(restored.RendererPositions, Is.EqualTo(configuration.RendererPositions));
                Assert.That(restored.Scale, Is.EqualTo(scale));
                Assert.That(restored.Loop, Is.True);
                Assert.That(restored.PrimaryColor, Is.EqualTo(Color.red));
                Assert.That(restored.Thickness, Is.EqualTo(configuration.Thickness));
                Assert.That(restored.FillOutStatus, Is.True);
                Assert.That(restored.FillOutColor, Is.EqualTo(Color.blue));
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);
                Assert.That(LogAssert.ignoreFailingMessages, Is.False);
            }
            finally
            {
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that finishing a freehand drawing on the server synchronizes its pivot, renderer positions,
        /// and original anchors without a local camera.
        /// </summary>
        /// <returns>An enumerator that waits for the server and checks the freehand drawing actions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestFreehandDrawingPivotSynchronization()
        {
            yield return AssertServerReady();
            Assert.That(Camera.main == null, Is.True);

            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null);
            Assert.That(surface != null, Is.True, "No initialized drawable surface was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            string parentName = GameFinder.GetDrawableSurfaceParentName(surface);
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            Vector3[] positions = { new(0.1f, 0.1f, 0f), new(0.3f, 0.2f, 0f), new(0.4f, 0.4f, 0f) };
            LineConf configuration = new()
            {
                ID = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N"),
                Position = new Vector3(0f, 0f, -0.01f),
                EulerAngles = Vector3.zero,
                Scale = Vector3.one,
                OrderInLayer = holder.OrderInLayer,
                AssociatedPage = holder.CurrentPage,
                RendererPositions = new Vector3[] { positions[0] },
                OriginalStartAnchor = positions[0],
                OriginalEndAnchor = positions[0],
                ColorKind = ColorKind.Monochrome,
                PrimaryColor = Color.red,
                Thickness = 0.005f,
                LineKind = LineKind.Solid,
                Tiling = 1f,
                LineCapStart = LineCapConf.CreateNone(),
                LineCapEnd = LineCapConf.CreateNone(),
                FreehandLine = true
            };

            try
            {
                DrawNetAction drawAction = new(surface.name, parentName, configuration) { Requester = 1 };
                drawAction.ExecuteOnServer();
                GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID);
                Assert.That(line != null, Is.True, "The server did not create the line.");
                for (int i = 1; i < positions.Length; i++)
                {
                    DrawingNetAction pointAction = new(surface.name, parentName, configuration.ID, positions[i], i)
                    { Requester = 1 };
                    pointAction.ExecuteOnServer();
                }

                DrawingFinishNetAction finishAction = new(surface.name, parentName, configuration.ID, false, null)
                { Requester = 1 };
                finishAction.ExecuteOnServer();

                LineConf finished = LineConf.GetLine(line);
                Vector3 expectedPivot = configuration.Position + positions[1];
                Assert.That(Vector3.Distance(finished.Position, expectedPivot), Is.LessThan(0.0001f));
                Assert.That(finished.RendererPositions.Length, Is.EqualTo(positions.Length));
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 expected = positions[i] - positions[1];
                    Assert.That(Vector3.Distance(finished.RendererPositions[i], expected), Is.LessThan(0.0001f));
                }
                Assert.That(finished.OriginalStartAnchor, Is.EqualTo(finished.RendererPositions[0]));
                Assert.That(finished.OriginalEndAnchor, Is.EqualTo(finished.RendererPositions[2]));
                Assert.That(finished.FreehandLine, Is.True);
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);
            }
            finally
            {
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that synchronization actions restore every populated page and preserve an empty trailing page.
        /// Replays serialized actions on the same initially empty whiteboard to simulate a joining client.
        /// </summary>
        /// <returns>An enumerator waiting for the server and destruction of the original lines.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDrawablePageSynchronization()
        {
            yield return AssertServerReady();
            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null
                    && !GameFinder.IsStickyNote(candidate)
                    && DrawableConfigManager.GetDrawableConfig(candidate).GetAllDrawableTypes().Count == 0);
            Assert.That(surface != null, Is.True, "No empty initialized whiteboard was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            int previousPage = holder.CurrentPage;
            int previousPageCount = holder.MaxPageSize;
            int previousOrder = holder.OrderInLayer;
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            string[] ids = new string[3];
            Color[] colors = { Color.red, Color.green, Color.blue };
            Vector3[] positions = { Vector3.zero, new(0.1f, 0f, 0f), new(0.1f, 0.1f, 0f) };

            try
            {
                holder.MaxPageSize = 4;
                GameDrawablePageManager.ChangeCurrentPage(surface, 1);
                for (int page = 0; page < ids.Length; page++)
                {
                    ids[page] = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N");
                    LineConf config = new()
                    {
                        ID = ids[page],
                        Position = Vector3.zero,
                        EulerAngles = Vector3.zero,
                        Scale = Vector3.one,
                        OrderInLayer = 1,
                        AssociatedPage = page,
                        RendererPositions = (Vector3[])positions.Clone(),
                        OriginalStartAnchor = positions[0],
                        OriginalEndAnchor = positions[2],
                        ColorKind = ColorKind.Monochrome,
                        PrimaryColor = colors[page],
                        Thickness = 0.005f,
                        LineKind = LineKind.Solid,
                        Tiling = 1f,
                        LineCapStart = LineCapConf.CreateNone(),
                        LineCapEnd = LineCapConf.CreateNone()
                    };
                    GameObject line = GameLineDrawer.ReDrawLine(surface, config);
                    Assert.That(line.activeSelf, Is.EqualTo(page == 1));
                }

                string[] serializedActions = DrawableSynchronizer.CreateSurfaceActions(surface)
                    .Select(ActionSerializer.Serialize).ToArray();
                foreach (string id in ids)
                {
                    Object.Destroy(GameFinder.FindAttachedOrLocalDescendant(surface, id));
                }
                yield return null;
                foreach (string id in ids)
                {
                    Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, id), Is.Null);
                }

                holder.MaxPageSize = 1;
                GameDrawablePageManager.ChangeCurrentPage(surface, 0, true);
                foreach (string serializedAction in serializedActions)
                {
                    ActionSerializer.Deserialize(serializedAction).ExecuteOnClient();
                }

                Assert.That(holder.CurrentPage, Is.EqualTo(1));
                Assert.That(holder.MaxPageSize, Is.EqualTo(4));
                for (int page = 0; page < ids.Length; page++)
                {
                    GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, ids[page]);
                    Assert.That(line != null, Is.True, $"The line on page {page} was not synchronized.");
                    LineConf restored = LineConf.GetLine(line);
                    Assert.That(restored.AssociatedPage, Is.EqualTo(page));
                    Assert.That(restored.PrimaryColor, Is.EqualTo(colors[page]));
                    Assert.That(restored.RendererPositions, Is.EqualTo(positions));
                    Assert.That(line.activeSelf, Is.EqualTo(page == 1));
                }

                for (int activePage = 0; activePage < 4; activePage++)
                {
                    GameDrawablePageManager.ChangeCurrentPage(surface, activePage);
                    for (int page = 0; page < ids.Length; page++)
                    {
                        GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, ids[page]);
                        Assert.That(line.activeSelf, Is.EqualTo(page == activePage));
                    }
                }
            }
            finally
            {
                foreach (string id in ids)
                {
                    if (id != null)
                    {
                        Object.Destroy(GameFinder.FindAttachedOrLocalDescendant(surface, id));
                    }
                }
                holder.MaxPageSize = previousPageCount;
                holder.CurrentPage = previousPage;
                holder.OrderInLayer = previousOrder;
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that a joining client restores a sticky note with text, an inactive Mind Map and an empty page.
        /// Also verifies the restored Mind Map hierarchy and visibility after a page change.
        /// </summary>
        /// <returns>An enumerator waiting for server startup and destruction of the original sticky note.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestStickyNotePageSynchronization()
        {
            yield return AssertServerReady();
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            GameObject surface = null;
            GameObject stickyNote = null;
            DrawableConfig config = new()
            {
                ParentID = ValueHolder.StickyNotePrefix + "-" + System.Guid.NewGuid().ToString("N"),
                Position = Vector3.zero,
                Rotation = Vector3.zero,
                Scale = ValueHolder.StickyNoteScale,
                Color = Color.yellow,
                Order = previousMaxOrder,
                OrderInLayer = 1,
                Description = "Page synchronization",
                CurrentPage = 0,
                MaxPageSize = 3,
                Visibility = true
            };

            try
            {
                stickyNote = GameStickyNoteManager.Spawn(config);
                surface = GameFinder.GetDrawableSurface(stickyNote);
                Assert.That(surface != null, Is.True);
                DrawableHolder holder = surface.GetComponent<DrawableHolder>();
                Vector3 position = surface.transform.position;
                GameObject parent = GameMindMapNode.Create(surface, ValueHolder.MindMapThemePrefix, "Root", position);
                GameObject child = GameMindMapNode.Create(surface, ValueHolder.MindMapSubthemePrefix,
                    "Child", position + surface.transform.right * 0.1f);
                GameObject branch = GameMindMapBranch.CreateBranchLine(child, parent);
                string parentId = parent.name;
                string childId = child.name;
                string branchId = branch.name;

                GameDrawablePageManager.ChangeCurrentPage(surface, 1);
                GameObject text = GameTexter.WriteText(surface, "Page 1", position, Color.black, Color.black,
                    false, 0f, 0.7f, holder.OrderInLayer, FontStyles.Normal);
                string textId = text.name;
                Assert.That(parent.activeSelf, Is.False);
                Assert.That(child.activeSelf, Is.False);
                Assert.That(branch.activeSelf, Is.False);
                Assert.That(text.activeSelf, Is.True);

                string surfaceId = surface.name;
                string[] actions = DrawableSynchronizer.CreateSurfaceActions(surface)
                    .Select(ActionSerializer.Serialize).ToArray();
                Assert.That(ActionSerializer.Deserialize(actions[0]), Is.TypeOf<StickyNoteSpawnNetAction>());
                Object.Destroy(surface.GetRootParent());
                yield return null;
                Assert.That(GameFinder.FindDrawableSurface(surfaceId, config.ParentID), Is.Null);

                foreach (string action in actions)
                {
                    ActionSerializer.Deserialize(action).ExecuteOnClient();
                }
                yield return null;
                surface = GameFinder.FindDrawableSurface(surfaceId, config.ParentID);
                Assert.That(surface != null, Is.True);
                holder = surface.GetComponent<DrawableHolder>();
                Assert.That(holder.CurrentPage, Is.EqualTo(1));
                Assert.That(holder.MaxPageSize, Is.EqualTo(3));
                Assert.That(holder.Description, Is.EqualTo(config.Description));

                parent = GameFinder.FindAttachedOrLocalDescendant(surface, parentId);
                child = GameFinder.FindAttachedOrLocalDescendant(surface, childId);
                branch = GameFinder.FindAttachedOrLocalDescendant(surface, branchId);
                text = GameFinder.FindAttachedOrLocalDescendant(surface, textId);
                Assert.That(parent != null && child != null && branch != null && text != null, Is.True);
                MMNodeValueHolder childHolder = child.GetComponent<MMNodeValueHolder>();
                Assert.That(childHolder.GetParent(), Is.SameAs(parent));
                Assert.That(childHolder.GetParentBranchLine(), Is.SameAs(branch));
                Assert.That(parent.GetComponent<MMNodeValueHolder>().GetChildren()[child], Is.SameAs(branch));
                Assert.That(MindMapNodeConf.GetNodeConf(parent).TextConf.Text, Is.EqualTo("Root"));
                Assert.That(MindMapNodeConf.GetNodeConf(child).TextConf.Text, Is.EqualTo("Child"));
                Assert.That(TextConf.GetText(text).Text, Is.EqualTo("Page 1"));

                GameObject[] objects = { parent, child, branch, text };
                for (int i = 0; i < objects.Length; i++)
                {
                    Assert.That(objects[i].GetComponent<AssociatedPageHolder>().AssociatedPage,
                        Is.EqualTo(i == 3 ? 1 : 0));
                }
                for (int page = 0; page < 3; page++)
                {
                    GameDrawablePageManager.ChangeCurrentPage(surface, page, true);
                    Assert.That(parent.activeSelf, Is.EqualTo(page == 0));
                    Assert.That(child.activeSelf, Is.EqualTo(page == 0));
                    Assert.That(branch.activeSelf, Is.EqualTo(page == 0));
                    Assert.That(text.activeSelf, Is.EqualTo(page == 1));
                }
            }
            finally
            {
                if (surface != null)
                {
                    Object.Destroy(surface.GetRootParent());
                }
                else if (stickyNote != null)
                {
                    Object.Destroy(stickyNote.GetRootParent());
                }
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that destroying a surface awaiting its final name stops asynchronous initialization.
        /// </summary>
        /// <returns>An enumerator waiting for destruction and the pending initialization continuation.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDestroyedDrawableSurfaceStopsInitialization()
        {
            yield return AssertServerReady();
            GameObject surface = new("PendingDrawable(Clone)") { tag = Tags.Drawable };
            try
            {
                DrawableSurface reference = new(surface);
                Assert.That(reference.InitFinishIndicator, Is.False);
                Assert.That(reference.InitializationAborted, Is.False);
                Object.Destroy(surface);
                yield return null;
                yield return null;

                Assert.That(surface == null, Is.True);
                Assert.That(reference.InitFinishIndicator, Is.False);
                Assert.That(reference.InitializationAborted, Is.True);
                Assert.That(reference.CurrentObject, Is.Null);
            }
            finally
            {
                if (surface != null)
                {
                    Object.Destroy(surface);
                }
            }
        }

        /// <summary>
        /// Verifies that an image on an inactive page is restored from serialized synchronization actions.
        /// Checks the image data, page assignment, visibility and trailing empty page.
        /// </summary>
        /// <returns>An enumerator waiting for server startup and removal of the original image.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestImagePageSynchronization()
        {
            yield return AssertServerReady();
            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null
                    && !GameFinder.IsStickyNote(candidate)
                    && DrawableConfigManager.GetDrawableConfig(candidate).GetAllDrawableTypes().Count == 0);
            Assert.That(surface != null, Is.True, "No empty initialized whiteboard was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            int previousPage = holder.CurrentPage;
            int previousPageCount = holder.MaxPageSize;
            int previousOrder = holder.OrderInLayer;
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            string id = ValueHolder.ImagePrefix + System.Guid.NewGuid().ToString("N");
            string fileName = id + ".png";
            string imagePath = ValueHolder.ImagePath + fileName;
            Assert.That(File.Exists(imagePath), Is.False);
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false);

            try
            {
                texture.SetPixels(new Color[] { Color.red, Color.green, Color.blue, Color.white });
                texture.Apply();
                byte[] data = texture.EncodeToPNG();
                holder.MaxPageSize = 3;
                GameDrawablePageManager.ChangeCurrentPage(surface, 1, true);
                ImageConf config = new()
                {
                    ID = id,
                    Path = fileName,
                    URL = string.Empty,
                    FileData = data,
                    Position = Vector3.zero,
                    EulerAngles = Vector3.zero,
                    Scale = Vector3.one,
                    OrderInLayer = 1,
                    AssociatedPage = 0,
                    ImageColor = Color.white
                };
                GameObject image = GameImage.RePlaceImage(surface, config);
                Assert.That(image.activeSelf, Is.False);
                string[] actions = DrawableSynchronizer.CreateSurfaceActions(surface)
                    .Select(ActionSerializer.Serialize).ToArray();
                DestroyTestImage(image);
                yield return null;
                Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, id), Is.Null);

                // Ensure restoration uses the transmitted bytes rather than an existing image file.
                File.Delete(imagePath);
                holder.MaxPageSize = 1;
                GameDrawablePageManager.ChangeCurrentPage(surface, 0, true);
                foreach (string action in actions)
                {
                    ActionSerializer.Deserialize(action).ExecuteOnClient();
                }

                image = GameFinder.FindAttachedOrLocalDescendant(surface, id);
                Assert.That(image != null, Is.True);
                ImageConf restored = ImageConf.GetImageConf(image);
                Assert.That(restored.FileData, Is.EqualTo(data));
                Assert.That(restored.AssociatedPage, Is.Zero);
                Assert.That(restored.ImageColor, Is.EqualTo(config.ImageColor));
                Assert.That(File.ReadAllBytes(imagePath), Is.EqualTo(data));
                Sprite sprite = image.GetComponent<UnityEngine.UI.Image>().sprite;
                Assert.That(sprite != null, Is.True);
                Assert.That(sprite.texture.width, Is.EqualTo(2));
                Assert.That(sprite.texture.height, Is.EqualTo(2));
                Assert.That(holder.CurrentPage, Is.EqualTo(1));
                Assert.That(holder.MaxPageSize, Is.EqualTo(3));
                Assert.That(image.activeSelf, Is.False);

                GameDrawablePageManager.ChangeCurrentPage(surface, 0);
                Assert.That(image.activeSelf, Is.True);
                GameDrawablePageManager.ChangeCurrentPage(surface, 2);
                Assert.That(image.activeSelf, Is.False);
            }
            finally
            {
                DestroyTestImage(GameFinder.FindAttachedOrLocalDescendant(surface, id));
                Object.Destroy(texture);
                File.Delete(imagePath);
                holder.MaxPageSize = previousPageCount;
                holder.CurrentPage = previousPage;
                holder.OrderInLayer = previousOrder;
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that a web image downloaded after synchronization is only visible on its associated page.
        /// Replays the serialized actions of a joining client and delays the HTTP response until the page
        /// state has been applied. The HTTP server is confined to the local machine.
        /// </summary>
        /// <returns>An enumerator waiting for server startup, image removal and download completion.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestWebImagePageSynchronization()
        {
            yield return AssertServerReady();
            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null
                    && !GameFinder.IsStickyNote(candidate)
                    && DrawableConfigManager.GetDrawableConfig(candidate).GetAllDrawableTypes().Count == 0);
            Assert.That(surface != null, Is.True, "No empty initialized whiteboard was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            int previousPage = holder.CurrentPage;
            int previousPageCount = holder.MaxPageSize;
            int previousOrder = holder.OrderInLayer;
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            string id = ValueHolder.ImagePrefix + System.Guid.NewGuid().ToString("N");
            string fileName = id + ".png";
            string imagePath = ValueHolder.ImagePath + fileName;
            Assert.That(File.Exists(imagePath), Is.False);
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false);
            TcpListener listener = new(IPAddress.Loopback, 0);
            TcpClient client = null;
            DownloadImage download = null;

            try
            {
                Color32[] pixels =
                {
                    new(255, 0, 0, 255), new(0, 255, 0, 255), new(0, 0, 255, 255), new(255, 255, 255, 255)
                };
                texture.SetPixels32(pixels);
                texture.Apply();
                byte[] data = texture.EncodeToPNG();

                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string url = $"http://127.0.0.1:{port}/image.png";
                holder.MaxPageSize = 3;
                GameDrawablePageManager.ChangeCurrentPage(surface, 1, true);
                ImageConf config = new()
                {
                    ID = id,
                    Path = fileName,
                    URL = url,
                    FileData = data,
                    Position = Vector3.zero,
                    EulerAngles = Vector3.zero,
                    Scale = Vector3.one,
                    OrderInLayer = 1,
                    AssociatedPage = 0,
                    ImageColor = Color.white
                };
                GameObject image = GameImage.RePlaceImage(surface, config);
                // The original image creation action stores the URL separately.
                image.GetComponent<ImageValueHolder>().URL = url;
                Assert.That(image.activeSelf, Is.False);
                AbstractNetAction[] actions = DrawableSynchronizer.CreateSurfaceActions(surface)
                    .Select(action => ActionSerializer.Deserialize(ActionSerializer.Serialize(action))).ToArray();
                Assert.That(actions.Length, Is.EqualTo(2));
                Assert.That(actions[0], Is.TypeOf<AddImageNetAction>());
                Assert.That(actions[1], Is.TypeOf<SynchronizeSurface>());
                AddImageNetAction imageAction = (AddImageNetAction)actions[0];
                Assert.That(imageAction.Web, Is.True);
                Assert.That(imageAction.Conf.FileData, Is.Empty);

                DestroyTestImage(image);
                yield return null;
                Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, id), Is.Null);
                File.Delete(imagePath);
                Assert.That(File.Exists(imageAction.Conf.Path), Is.False);

                holder.MaxPageSize = 1;
                GameDrawablePageManager.ChangeCurrentPage(surface, 0, true);
                imageAction.ExecuteOnClient();
                download = surface.GetComponent<DownloadImage>();
                Assert.That(download != null, Is.True, "The image restoration did not start a download.");
                Assert.That(download.GetTexture(), Is.Null);

                actions[1].ExecuteOnClient();
                Assert.That(holder.CurrentPage, Is.EqualTo(1));
                Assert.That(holder.MaxPageSize, Is.EqualTo(3));
                Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, id), Is.Null);

                // Do not respond to the image request until synchronization has applied the page state.
                float deadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < deadline && !listener.Pending())
                {
                    yield return null;
                }
                Assert.That(listener.Pending(), Is.True, "The local HTTP server did not receive a connection.");
                client = listener.AcceptTcpClient();
                NetworkStream stream = client.GetStream();
                yield return RespondToImageRequest(stream, data);

                deadline = Time.realtimeSinceStartup + 10f;
                image = GameFinder.FindAttachedOrLocalDescendant(surface, id);
                while (Time.realtimeSinceStartup < deadline && image == null)
                {
                    yield return null;
                    image = GameFinder.FindAttachedOrLocalDescendant(surface, id);
                }
                Assert.That(image != null, Is.True, "The downloaded web image was not restored.");
                ImageConf restored = ImageConf.GetImageConf(image);
                Assert.That(restored.AssociatedPage, Is.Zero);
                Assert.That(restored.FileData, Is.Not.Empty);
                Assert.That(File.ReadAllBytes(imagePath), Is.EqualTo(restored.FileData));
                Sprite sprite = image.GetComponent<UnityEngine.UI.Image>().sprite;
                Assert.That(sprite != null, Is.True);
                Assert.That(sprite.texture.width, Is.EqualTo(2));
                Assert.That(sprite.texture.height, Is.EqualTo(2));
                Assert.That(sprite.texture.GetPixels32(), Is.EqualTo(pixels));
                Assert.That(holder.CurrentPage, Is.EqualTo(1));
                Assert.That(holder.MaxPageSize, Is.EqualTo(3));
                Assert.That(image.activeSelf, Is.False, "The web image is visible on the wrong page.");

                GameDrawablePageManager.ChangeCurrentPage(surface, 0);
                Assert.That(image.activeSelf, Is.True);
                GameDrawablePageManager.ChangeCurrentPage(surface, 2);
                Assert.That(image.activeSelf, Is.False);
            }
            finally
            {
                if (download != null)
                {
                    Object.Destroy(download);
                }
                client?.Dispose();
                listener.Stop();
                DestroyTestImage(GameFinder.FindAttachedOrLocalDescendant(surface, id));
                Object.Destroy(texture);
                File.Delete(imagePath);
                holder.MaxPageSize = previousPageCount;
                holder.CurrentPage = previousPage;
                holder.OrderInLayer = previousOrder;
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Waits for the local HTTP image request and sends the PNG response.
        /// Does not block the Unity main thread while waiting for request data.
        /// </summary>
        /// <param name="stream">The network stream of the accepted local client connection.</param>
        /// <param name="data">The PNG image data to send in the response.</param>
        /// <returns>An enumerator waiting for the HTTP request headers.</returns>
        private static IEnumerator RespondToImageRequest(NetworkStream stream, byte[] data)
        {
            byte[] buffer = new byte[4096];
            StringBuilder request = new();
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline && !request.ToString().Contains("\r\n\r\n"))
            {
                if (stream.DataAvailable)
                {
                    int count = stream.Read(buffer, 0, buffer.Length);
                    request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                }
                else
                {
                    yield return null;
                }
            }

            Assert.That(request.ToString(), Does.StartWith("GET /image.png HTTP/"));
            Assert.That(request.ToString(), Does.Contain("\r\n\r\n"), "The HTTP request is incomplete.");
            string header =
                $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {data.Length}\r\n"
                + "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.WriteTimeout = 1000;
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(data, 0, data.Length);
        }

        /// <summary>
        /// Destroys a test image and its independently created sprite and texture.
        /// </summary>
        /// <param name="image">The test image to destroy, or null if it does not exist.</param>
        private static void DestroyTestImage(GameObject image)
        {
            if (image != null)
            {
                Sprite sprite = image.GetComponent<UnityEngine.UI.Image>().sprite;
                if (sprite != null)
                {
                    Object.Destroy(sprite.texture);
                    Object.Destroy(sprite);
                }
                Object.Destroy(image);
            }
        }

        /// <summary>
        /// Verifies the server role, spawned network objects and absence of local player input.
        /// Exercises the GUI query with desktop input and no event system to cover the original exception.
        /// </summary>
        /// <returns>An enumerator that waits for server initialization and verifies its state.</returns>
        private static IEnumerator AssertServerReady()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null, Is.True, "The network manager is missing.");
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }

            Assert.That(manager.IsServer && !manager.IsClient && !manager.IsHost, Is.True);
            Assert.That(manager.IsListening && !manager.ShutdownInProgress, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.Zero, "The test requires an isolated server.");
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);
            Assert.That(Network.ActionNetworkInst.NetworkManager, Is.SameAs(manager));
            Assert.That(UserSetting.Instance.InputType, Is.EqualTo(PlayerInputType.None));
            Assert.That(LocalPlayer.Instance == null, Is.True, "The server spawned a local player.");
            foreach (NetworkObject networkObject in Object.FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            {
                Assert.That(networkObject.IsSpawned && networkObject.IsPlayerObject, Is.False,
                            "A player object was spawned without a client.");
            }
            Assert.That(Object.FindObjectsByType<CitySelectionManager>(FindObjectsSortMode.None), Is.Not.Empty);
            Assert.That(EventSystem.current == null, Is.True, "The test requires no event system.");

            UserSetting settings = UserSetting.Instance;
            PlayerInputType previousInputType = settings.InputType;
            try
            {
                settings.InputType = PlayerInputType.DesktopPlayer;
                Assert.That(Raycasting.IsMouseOverGUI(), Is.False);
            }
            finally
            {
                settings.InputType = previousInputType;
            }

            // Allow the city selection components to run their regular updates without a local player.
            float observationDeadline = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < observationDeadline)
            {
                yield return null;
            }
            Assert.That(LocalPlayer.Instance == null, Is.True);
            Assert.That(manager.IsListening, Is.True);
            // The test runner must still fail on unexpected errors, assertions and exceptions.
            Assert.That(LogAssert.ignoreFailingMessages, Is.False);
        }
    }
}
