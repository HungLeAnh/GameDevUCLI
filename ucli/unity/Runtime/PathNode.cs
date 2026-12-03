using System;

namespace Ucli
{
    /// <summary>Where a path walk currently stands: on an object, or on a type (static member access).</summary>
    internal readonly struct PathNode
    {
        public readonly object Value;
        public readonly Type StaticType;

        private PathNode(object value, Type staticType)
        {
            Value = value;
            StaticType = staticType;
        }

        public static PathNode OfValue(object value) => new PathNode(value, null);

        public static PathNode OfType(Type type) => new PathNode(null, type);

        public bool IsStatic => StaticType != null;

        public Type RuntimeType => StaticType ?? Value.GetType();

        /// <summary>The type itself when the walk ended on a type, otherwise the object.</summary>
        public object Result => IsStatic ? StaticType : Value;
    }
}
