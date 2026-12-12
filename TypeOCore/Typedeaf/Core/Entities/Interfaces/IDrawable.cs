using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces;

namespace TypeOEngine.Typedeaf.Core
{
    namespace Entities.Interfaces
    {
        /// <summary>Defines an object that can be drawn in a specified order.</summary>
        public interface IDrawable : IComparable<IDrawable>
        {

            /// <summary>
            /// Gets or sets a value indicating whether the component is hidden.
            /// </summary>
            [TypeOProperty("Gets or sets a value indicating whether the component is hidden.", false, Group = "Rendering")]
            public bool Hidden { get; set; }

            /// <summary>Hides this drawable when an event reaches the input.</summary>
            [TypeOEventHandler]
            public void Hide() => Hidden = true;

            /// <summary>Shows this drawable when an event reaches the input.</summary>
            [TypeOEventHandler]
            public void Show() => Hidden = false;

            /// <summary>
            /// Gets or sets the draw order of the object.
            /// </summary>
            [TypeOProperty("Gets or sets the draw order of the object.", 0, Group = "Rendering")]
            public int DrawOrder { get; set; }
            
            /// <summary>Draws the object to the specified canvas.</summary>
            public void Draw(ICanvas canvas);

            int IComparable<IDrawable>.CompareTo(IDrawable other)
            {
                if(other == null) return 1;

                return DrawOrder.CompareTo(other.DrawOrder);
            }
        }
    }
}
