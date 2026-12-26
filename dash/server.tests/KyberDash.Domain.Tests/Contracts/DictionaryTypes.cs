using System.Collections;

namespace KyberDash.Domain.Tests.Contracts;

/// <summary>Recognises dictionary types when a test checks the shape of a contract.</summary>
internal static class DictionaryTypes
{
    /// <summary>Returns whether the type is, or implements, a generic or non-generic dictionary.</summary>
    internal static bool IsDictionaryType(Type type)
    {
        if (typeof(IDictionary).IsAssignableFrom(type))
            return true;

        if (type.IsGenericType)
        {
            Type genericDefinition = type.GetGenericTypeDefinition();
            if (genericDefinition == typeof(IDictionary<,>) || genericDefinition == typeof(IReadOnlyDictionary<,>))
                return true;
        }

        return type.GetInterfaces().Any(static iface =>
            iface.IsGenericType
            && (iface.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                || iface.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));
    }
}
