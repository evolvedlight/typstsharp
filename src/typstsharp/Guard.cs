using System.Diagnostics.CodeAnalysis;

namespace typstsharp;

internal static class Guard
{
    internal static void NotNull([NotNull] object? value, string paramName)
    {
        if (value is null)
            throw new ArgumentNullException(paramName);
    }

    internal static void NotNullOrEmpty([NotNull] string? value, string paramName)
    {
        NotNull(value, paramName);
        if (value.Length == 0)
            throw new ArgumentException("The value cannot be an empty string.", paramName);
    }

    internal static void NotNegative(int value, string paramName)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(paramName, value, "The value must be non-negative.");
    }

    internal static void NotDisposed(bool disposed, object instance)
    {
        if (disposed)
            throw new ObjectDisposedException(instance.GetType().FullName);
    }
}
