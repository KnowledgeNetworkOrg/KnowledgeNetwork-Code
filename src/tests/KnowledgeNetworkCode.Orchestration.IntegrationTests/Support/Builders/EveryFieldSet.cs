using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

/// <summary>
/// Fills every field of a record with a value that is not its default, and compares each field back,
/// so a field the store forgets fails a test rather than disappearing on a restart.
/// </summary>
internal static class EveryFieldSet
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Fills every settable property of <paramref name="fresh"/>, except the named ones.</summary>
    public static T Filled<T>(T fresh, params string[] exemptions) where T : class =>
        (T)FillObject(fresh, typeof(T), "", Exemptions(typeof(T), exemptions))!;

    /// <summary>Checks every settable property of <paramref name="actual"/> reads as <paramref name="expected"/> had it.</summary>
    public static void ReadsBackTheSame<T>(T expected, T actual, params string[] exemptions) where T : class =>
        CompareObject(expected, actual, typeof(T), "", Exemptions(typeof(T), exemptions));

    private static object? FillObject(object? fresh, Type type, string path, IReadOnlySet<string> exemptions)
    {
        var filled = fresh ?? NewInstance(type, path);
        var untouched = NewInstance(type, path);

        foreach (var property in SettableProperties(type))
        {
            if (path.Length == 0 && exemptions.Contains(property.Name))
            {
                continue;
            }

            var empty = property.GetValue(untouched);
            var after = FillValue(property.PropertyType, empty, Join(path, property.Name));

            if (AsJson(empty, property.PropertyType) == AsJson(after, property.PropertyType))
            {
                throw new InvalidOperationException(
                    $"The {Join(path, property.Name)} property is already its filled value.");
            }

            property.SetValue(filled, after);
        }

        return filled;
    }

    private static object? FillValue(Type type, object? current, string path)
    {
        var underlying = Nullable.GetUnderlyingType(type);

        if (underlying is not null)
        {
            return FillValue(underlying, current, path);
        }

        if (IsSimple(type))
        {
            return FillSimple(type, current, path);
        }

        if (type.IsEnum)
        {
            return FillEnum(type, current, path);
        }

        if (type.IsArray || IsList(type))
        {
            var elementType = ElementType(type);
            var item = FillValue(elementType, null, $"{path}[0]");

            if (type.IsArray)
            {
                var array = Array.CreateInstance(elementType, 1);
                array.SetValue(item, 0);

                return array;
            }

            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
            list.Add(item);

            return list;
        }

        if (type.GetConstructor(Type.EmptyTypes) is not null)
        {
            if (!SettableProperties(type).Any())
            {
                throw new InvalidOperationException(
                    $"The {path} property is a {type.Name}, which has no settable property to fill.");
            }

            return FillObject(null, type, path, new HashSet<string>());
        }

        var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);

        if (constructors.Length == 1)
        {
            var arguments = constructors[0].GetParameters()
                .Select(parameter => FillValue(parameter.ParameterType, null, Join(path, parameter.Name ?? "argument")))
                .ToArray();

            return constructors[0].Invoke(arguments);
        }

        throw new InvalidOperationException($"The {path} property is a {type.Name}, which cannot be filled.");
    }

    private static object FillSimple(Type type, object? current, string path)
    {
        if (type == typeof(string))
        {
            var text = $"filled-{path}";

            return current is string sameText && sameText == text ? $"{text}-again" : text;
        }

        if (type == typeof(bool))
        {
            var filled = NumberFor(path) % 2 == 0;

            return current is bool sameBool && sameBool == filled ? !filled : filled;
        }

        if (type == typeof(int))
        {
            var value = (int)NumberFor(path);

            return current is int sameInt && sameInt == value
                ? (value == int.MaxValue ? value - 1 : value + 1)
                : value;
        }

        if (type == typeof(long))
        {
            var value = NumberFor(path);

            return current is long sameLong && sameLong == value
                ? (value == long.MaxValue ? value - 1 : value + 1)
                : value;
        }

        if (type == typeof(short))
        {
            var value = current as short? ?? 0;

            return value == short.MaxValue ? (short)(value - 1) : (short)(value + 1);
        }

        if (type == typeof(byte))
        {
            var value = current as byte? ?? 0;

            return value == byte.MaxValue ? (byte)(value - 1) : (byte)(value + 1);
        }

        if (type == typeof(uint))
        {
            var value = current as uint? ?? 0U;

            return value == uint.MaxValue ? value - 1 : value + 1;
        }

        if (type == typeof(ulong))
        {
            var value = current as ulong? ?? 0UL;

            return value == ulong.MaxValue ? value - 1 : value + 1;
        }

        if (type == typeof(double))
        {
            return (current as double? ?? 0d) + 1.5d;
        }

        if (type == typeof(float))
        {
            return (current as float? ?? 0f) + 1.5f;
        }

        if (type == typeof(decimal))
        {
            var value = NumberFor(path) + 0.25m;

            return current is decimal sameDecimal && sameDecimal == value ? value + 1m : value;
        }

        if (type == typeof(DateTimeOffset))
        {
            var value = DateTimeOffset.UnixEpoch.AddMilliseconds(NumberFor(path));

            return current is DateTimeOffset sameMoment && sameMoment == value ? value.AddDays(1) : value;
        }

        if (type == typeof(TimeSpan))
        {
            var value = TimeSpan.FromMilliseconds(NumberFor(path));

            return current is TimeSpan sameSpan && sameSpan == value ? value.Add(TimeSpan.FromSeconds(1)) : value;
        }

        throw new InvalidOperationException($"A {type.Name} has no filled value.");
    }

    private static long NumberFor(string path)
    {
        var value = 1L;

        foreach (var character in path)
        {
            value = (value * 31 + character) % 100_000;
        }

        return value == 0 ? 1 : value;
    }

    private static object FillEnum(Type type, object? current, string path)
    {
        foreach (var value in Enum.GetValues(type).Cast<object>())
        {
            if (!Equals(value, current))
            {
                return value;
            }
        }

        throw new InvalidOperationException($"The {path} property is a {type.Name} with no other value.");
    }

    private static void CompareObject(
        object? expected,
        object? actual,
        Type type,
        string path,
        IReadOnlySet<string> exemptions)
    {
        if (expected is null || actual is null)
        {
            if (expected is not null || actual is not null)
            {
                Fail(path, expected, actual);
            }

            return;
        }

        foreach (var property in SettableProperties(type))
        {
            if (path.Length == 0 && exemptions.Contains(property.Name))
            {
                continue;
            }

            CompareValue(
                property.GetValue(expected),
                property.GetValue(actual),
                property.PropertyType,
                Join(path, property.Name));
        }
    }

    private static void CompareValue(object? expected, object? actual, Type type, string path)
    {
        var underlying = Nullable.GetUnderlyingType(type);

        if (underlying is not null)
        {
            type = underlying;
        }

        if (expected is null || actual is null)
        {
            if (expected is not null || actual is not null)
            {
                Fail(path, expected, actual);
            }

            return;
        }

        if (IsSimple(type) || type.IsEnum)
        {
            AsJson(actual, type).ShouldBe(AsJson(expected, type), $"The {path} property was not read back as it was written.");

            return;
        }

        if (type.IsArray || IsList(type))
        {
            var expectedItems = ((IEnumerable)expected).Cast<object?>().ToArray();
            var actualItems = ((IEnumerable)actual).Cast<object?>().ToArray();

            actualItems.Length.ShouldBe(
                expectedItems.Length, $"The {path} list was not read back as it was written.");

            var elementType = ElementType(type);

            for (var at = 0; at < expectedItems.Length; at++)
            {
                CompareValue(expectedItems[at], actualItems[at], elementType, $"{path}[{at}]");
            }

            return;
        }

        CompareObject(expected, actual, type, path, new HashSet<string>());
    }

    private static void Fail(string path, object? expected, object? actual) =>
        actual.ShouldBe(expected, $"The {path} property was not read back as it was written.");

    private static object NewInstance(Type type, string path) =>
        Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"The {path} property's {type.Name} could not be made.");

    private static HashSet<string> Exemptions(Type type, string[] exemptions)
    {
        var settable = SettableProperties(type).Select(property => property.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var exemption in exemptions)
        {
            if (!settable.Contains(exemption))
            {
                throw new InvalidOperationException($"The {type.Name} type has no settable {exemption} property.");
            }
        }

        return [.. exemptions];
    }

    private static IEnumerable<PropertyInfo> SettableProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetSetMethod() is not null && property.GetIndexParameters().Length == 0);

    private static bool IsSimple(Type type) =>
        type == typeof(string)
        || type == typeof(bool)
        || type == typeof(int)
        || type == typeof(long)
        || type == typeof(short)
        || type == typeof(byte)
        || type == typeof(uint)
        || type == typeof(ulong)
        || type == typeof(double)
        || type == typeof(float)
        || type == typeof(decimal)
        || type == typeof(DateTimeOffset)
        || type == typeof(TimeSpan);

    private static bool IsList(Type type) =>
        type.IsGenericType
        && type.GetGenericTypeDefinition() is var definition
        && (definition == typeof(List<>)
            || definition == typeof(IList<>)
            || definition == typeof(IReadOnlyList<>)
            || definition == typeof(ICollection<>)
            || definition == typeof(IEnumerable<>)
            || definition == typeof(IReadOnlyCollection<>));

    private static Type ElementType(Type type) =>
        type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];

    private static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";

    private static string AsJson(object? value, Type type) => JsonSerializer.Serialize(value, type, JsonOptions);
}
