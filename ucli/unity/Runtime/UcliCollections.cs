using System;
using System.Collections;
using System.Linq;

namespace Ucli
{
    /// <summary>[index] access: IList by position, IDictionary by key.</summary>
    internal static class UcliCollections
    {
        private const int MaxKeysListed = 10;

        public static object Read(object container, object key)
        {
            if (container is IDictionary dictionary)
            {
                var typedKey = UcliValues.Coerce(key, GenericArgument(container, typeof(System.Collections.Generic.IDictionary<,>), 0));
                if (!dictionary.Contains(typedKey)) throw KeyNotFound(dictionary, key);
                return dictionary[typedKey];
            }
            if (container is IList list)
            {
                var position = RequirePosition(list, key);
                return list[position];
            }
            throw NotIndexable(container);
        }

        public static void Write(object container, object key, Func<Type, object> makeValue)
        {
            if (container is IDictionary dictionary)
            {
                var typedKey = UcliValues.Coerce(key, GenericArgument(container, typeof(System.Collections.Generic.IDictionary<,>), 0));
                dictionary[typedKey] = makeValue(GenericArgument(container, typeof(System.Collections.Generic.IDictionary<,>), 1));
                return;
            }
            if (container is IList list)
            {
                var position = RequirePosition(list, key);
                list[position] = makeValue(ElementType(container));
                return;
            }
            throw NotIndexable(container);
        }

        private static int RequirePosition(IList list, object key)
        {
            if (!(key is int position)) throw new UcliPathException($"a list needs an integer index, got [\"{key}\"]");
            if (position < 0 || position >= list.Count)
                throw new UcliPathException($"index {position} out of range (count {list.Count})");
            return position;
        }

        private static Exception KeyNotFound(IDictionary dictionary, object key)
        {
            var keys = dictionary.Keys.Cast<object>().Take(MaxKeysListed).Select(k => k?.ToString());
            return new UcliPathException($"key '{key}' not found (keys: {string.Join(", ", keys)})");
        }

        private static Exception NotIndexable(object container)
        {
            return new UcliPathException($"cannot index {container.GetType().Name}: it is neither a list nor a dictionary");
        }

        private static Type ElementType(object list)
        {
            var type = list.GetType();
            if (type.IsArray) return type.GetElementType();
            return GenericArgument(list, typeof(System.Collections.Generic.IList<>), 0);
        }

        /// <summary>Argument `index` of the generic interface the object implements, or object when it only implements the loose one.</summary>
        private static Type GenericArgument(object container, Type genericInterface, int index)
        {
            var implemented = container.GetType().GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == genericInterface);
            return implemented == null ? typeof(object) : implemented.GetGenericArguments()[index];
        }
    }
}
