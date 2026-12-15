using SEE.Game.Drawable.Configurations;
using SEE.Net.Actions;
using SEE.Net.Actions.Drawable;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.Drawable
{
    /// <summary>
    /// This class synchronizes the order in layer, the <see cref="DrawableType"/>
    /// objects as well as sticky notes to all clients.
    /// </summary>
    public static class DrawableSynchronizer
    {
        /// <summary>
        /// Synchronizes the global layer order and the state of all active drawable surfaces with a joining client.
        /// Each surface is restored before its final page state is applied.
        /// </summary>
        /// <param name="client">The ID of the joining client.</param>
        public static void Synchronize(ulong client)
        {
            ulong[] clients = { client };
            new SynchronizeCurrentOrderInLayer(ValueHolder.MaxOrderInLayer).Execute(clients);

            foreach (GameObject drawable in GameObject.FindGameObjectsWithTag(Tags.Drawable))
            {
                foreach (AbstractNetAction action in CreateSurfaceActions(drawable))
                {
                    action.Execute(clients);
                }
            }
        }

        /// <summary>
        /// Creates the actions required to restore a drawable surface, including objects on inactive pages.
        /// Mind Map nodes are restored in hierarchy order. The final action applies the source page state.
        /// </summary>
        /// <param name="drawable">The initialized drawable surface to synchronize.</param>
        /// <returns>The ordered network actions for the surface and its contents.</returns>
        internal static IEnumerable<AbstractNetAction> CreateSurfaceActions(GameObject drawable)
        {
            DrawableConfig config = DrawableConfigManager.GetDrawableConfig(drawable);
            if (GameFinder.IsStickyNote(drawable))
            {
                yield return new StickyNoteSpawnNetAction(config);
            }

            foreach (LineConf line in config.LineConfigs)
            {
                yield return new DrawNetAction(config.ID, config.ParentID, line);
            }
            foreach (TextConf text in config.TextConfigs)
            {
                yield return new WriteTextNetAction(config.ID, config.ParentID, text);
            }
            foreach (ImageConf image in config.ImageConfigs)
            {
                yield return new AddImageNetAction(config.ID, config.ParentID, image);
            }
            foreach (MindMapNodeConf node in config.MindMapNodeConfigs)
            {
                yield return new MindMapCreateNodeNetAction(config.ID, config.ParentID, node);
            }

            yield return new SynchronizeSurface(config, true);
        }
    }
}
