using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace AppLock.Tests;

/// <summary>Minimal xunit-shaped runner so the suite needs no package restore.</summary>
public static class Test
{
    private static readonly List<(string Suite, string Name, Action Body)> Registered = new();

    public static void Case(string suite, string name, Action body) => Registered.Add((suite, name, body));

    public static int RunAll()
    {
        var passed = 0;
        var failed = new List<string>();
        var stopwatch = Stopwatch.StartNew();

        foreach (var group in Registered.GroupBy(t => t.Suite))
        {
            Console.WriteLine();
            Console.WriteLine($"  {group.Key}");
            Console.WriteLine($"  {new string('-', group.Key.Length)}");

            foreach (var (_, name, body) in group)
            {
                try
                {
                    body();
                    passed++;
                    WriteColored("    PASS  ", ConsoleColor.Green);
                    Console.WriteLine(name);
                }
                catch (Exception ex)
                {
                    failed.Add($"{group.Key} / {name}: {ex.Message}");
                    WriteColored("    FAIL  ", ConsoleColor.Red);
                    Console.WriteLine($"{name}");
                    Console.WriteLine($"          {ex.Message}");
                }
            }
        }

        stopwatch.Stop();
        Console.WriteLine();
        Console.WriteLine(new string('=', 72));
        Console.WriteLine($"  {passed} passed, {failed.Count} failed  ({stopwatch.ElapsedMilliseconds} ms)");
        Console.WriteLine(new string('=', 72));

        if (failed.Count == 0)
            return 0;

        Console.WriteLine();
        foreach (var failure in failed)
            Console.WriteLine("  FAILED: " + failure);

        return 1;
    }

    private static void WriteColored(string text, ConsoleColor color)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = previous;
    }
}

public static class Assert
{
    public static void True(bool condition, string because)
    {
        if (!condition)
            throw new InvalidOperationException("Expected true: " + because);
    }

    public static void False(bool condition, string because)
    {
        if (condition)
            throw new InvalidOperationException("Expected false: " + because);
    }

    public static void Equal<T>(T expected, T actual, string because)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected <{expected}> but got <{actual}>: {because}");
    }

    public static void NotEqual<T>(T unexpected, T actual, string because)
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
            throw new InvalidOperationException($"Did not expect <{unexpected}>: {because}");
    }

    public static void NotNull(object? value, string because)
    {
        if (value is null)
            throw new InvalidOperationException("Expected a value: " + because);
    }

    public static void Null(object? value, string because)
    {
        if (value is not null)
            throw new InvalidOperationException("Expected null: " + because);
    }

    public static void Throws<TException>(Action action, string because) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Expected {typeof(TException).Name} but got {ex.GetType().Name}: {because}");
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}: {because}");
    }
}
