using Cysharp.Threading.Tasks;
using SEE.Graphs;
using SEE.Game.Drawable.Configurations;
using SEE.Events;
using System;
using UnityEngine;
using SEE.Graphs.Events;

namespace SEE.Game.Drawable
{
    /// <summary>
    /// Class used by the <see cref="DrawableManagerWindow"> to detect changes to a drawable surface.
    /// </summary>
    public class DrawableSurface : Observable<ChangeEvent>
    {
        /// <summary>
        /// Creates a new <see cref="DrawableSurface"/> instance.
        ///
        /// If the <paramref name="surface"/> is not null has a <see cref="Tags.Drawable"/> tag,
        /// the instantiation is considered incomplete and <see cref="InitAsync"/> will
        /// be triggered to complete the instantiation asynchronously.
        /// </summary>
        /// <param name="surface">The depending surface for the instantiation.</param>
        public DrawableSurface(GameObject surface)
        {
            if (surface != null && surface.CompareTag(Tags.Drawable))
            {
                initFinishIndicator = false;
                InitAsync(surface).Forget();
            }
        }

        /// <summary>
        /// Initializes the surface after its final name has been assigned.
        /// Stops initialization if the GameObject is destroyed while waiting.
        /// </summary>
        /// <param name="surface">The depending surface for the instantiation.</param>
        /// <returns>A task that completes initialization or stops when the surface is destroyed.</returns>
        private async UniTaskVoid InitAsync(GameObject surface)
        {
            while (surface != null && GameFinder.GetUniqueID(surface).Contains("Clone"))
            {
                await UniTask.Yield();
            }
            if (surface == null)
            {
                InitializationAborted = true;
                return;
            }

            DrawableConfig config = DrawableConfigManager.GetDrawableConfig(surface);
            description = config.Description;
            lighting = config.Lighting;
            visibility = config.Visibility;
            color = config.Color;
            id = Guid.NewGuid();
            this.surface = surface;
            initFinishIndicator = true;
        }

        /// <summary>
        /// Indicator of whether the instantiation is complete.
        /// </summary>
        private bool initFinishIndicator;

        /// <summary>
        /// Whether initialization stopped because the surface was destroyed before it was ready.
        /// </summary>
        internal bool InitializationAborted { get; private set; }

        /// <summary>
        /// Property for the indicator of the instantiation.
        /// </summary>
        public bool InitFinishIndicator
        {
            get { return initFinishIndicator; }
        }

        /// <summary>
        /// The guid.
        /// </summary>
        private Guid id;

        /// <summary>
        /// The <see cref="Guid"/> of the <see cref="DrawableSurface"/> component.
        /// </summary>
        public Guid ID { get { return id; } }

        /// <summary>
        /// Configuration file of the surface on start.
        /// The values can be wrong.
        /// It's only necessary for getting the depending game object.
        /// </summary>
        private GameObject surface;

        /// <summary>
        /// The current depending object of the <see cref="DrawableConfig"/>.
        /// </summary>
        public GameObject CurrentObject { get => surface; }

        /// <summary>
        /// Attribute for the description.
        /// </summary>
        private string description;

        /// <summary>
        /// Description property.
        /// </summary>
        public string Description
        {
            get => description;
            set
            {
                description = value;
                Notify(new DescriptionChangeEvent(id, this));
            }
        }

        /// <summary>
        /// Attribute for the color.
        /// </summary>
        private Color color;

        /// <summary>
        /// Color property.
        /// </summary>
        public Color Color
        {
            get => color;
            set
            {
                color = value;
                Notify(new ColorChangeEvent(id, this));
            }
        }

        /// <summary>
        /// Attribute for the lighting.
        /// </summary>
        private bool lighting;

        /// <summary>
        /// Lighting property.
        /// </summary>
        public bool Lighting
        {
            get => lighting;
            set
            {
                lighting = value;
                Notify(new LightingChangeEvent(id, this));
            }
        }

        /// <summary>
        /// Attribute for the visibility.
        /// </summary>
        private bool visibility;

        /// <summary>
        /// Visibility property.
        /// </summary>
        public bool Visibility
        {
            get => visibility;
            set
            {
                visibility = value;
                Notify(new VisibilityChangeEvent(id, this));
            }
        }

        /// <summary>
        /// Attribute for the current selected page.
        /// </summary>
        private int currentPage;

        /// <summary>
        /// Current selected page property.
        /// </summary>
        public int CurrentPage
        {
            get => currentPage;
            set
            {
                currentPage = value;
                Notify(new PageChangeEvent(id, this));
            }
        }
    }
}
