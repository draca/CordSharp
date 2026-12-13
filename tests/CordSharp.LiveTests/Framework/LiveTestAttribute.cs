namespace CordSharp.LiveTests.Framework;

/// <summary>
///     Marks a method <c>Task Name(LiveContext ctx)</c> as a live test. Tests run in declaration order within a class,
///     classes in the order of <see cref="LiveSuiteAttribute.Order" />.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveTestAttribute : Attribute
{
    public LiveTestAttribute(string description)
    {
        Description = description;
    }

    public string Description { get; }

    /// <summary>Needs a human (TesterUserId) to click or type something in Discord. Only runs with --interactive.</summary>
    public bool Interactive { get; init; }

    /// <summary>Uses extra gateway identifies (out of 1000 a day) or is otherwise expensive. Only runs with --slow.</summary>
    public bool Slow { get; init; }
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class LiveSuiteAttribute : Attribute
{
    public LiveSuiteAttribute(string name, int order)
    {
        Name = name;
        Order = order;
    }

    public string Name { get; }
    public int Order { get; }
}

/// <summary>Thrown by <see cref="Check" /> when a test fails</summary>
public sealed class LiveTestFailure : Exception
{
    public LiveTestFailure(string message) : base(message)
    {
    }
}

/// <summary>Thrown to skip a test, e.g. when the guild lacks a feature</summary>
public sealed class LiveTestSkipped : Exception
{
    public LiveTestSkipped(string reason) : base(reason)
    {
    }
}
