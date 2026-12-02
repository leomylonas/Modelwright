using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Optional language-neutral model data types and independent helpers for rendering them.</summary>
public static class ModelDataTypes
{
    /// <summary>Text.</summary>
    public const string String = "string";

    /// <summary>A signed 32-bit integer.</summary>
    public const string Int = "int";

    /// <summary>A signed 64-bit integer.</summary>
    public const string Long = "long";

    /// <summary>A decimal number.</summary>
    public const string Decimal = "decimal";

    /// <summary>A Boolean value.</summary>
    public const string Bool = "bool";

    /// <summary>A calendar date without a time of day.</summary>
    public const string Date = "date";

    /// <summary>A date and time of day without a specified time zone.</summary>
    public const string DateTime = "datetime";

    /// <summary>A globally unique identifier.</summary>
    public const string Guid = "guid";

    private static readonly string[] Names = [String, Int, Long, Decimal, Bool, Date, DateTime, Guid];

    /// <summary>Registers the standard model data type identifiers as programmatic roots in the caller's metamodel.</summary>
    /// <param name="workspace">The workspace to register the roots with.</param>
    /// <param name="createModel">Creates a fresh metamodel root with the supplied identifier.</param>
    /// <remarks>The factory runs once per identifier on each build. No target language mappings are registered.</remarks>
    public static WorkspaceBuilder AddDefaultModelDataTypes<T>(this WorkspaceBuilder workspace, Func<string, T> createModel)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(createModel);

        foreach (var name in Names)
            workspace.AddProgrammaticModel(() => createModel(name));

        return workspace;
    }

    /// <summary>Returns the C# type spelling and CLR type for the given model data type identifier.</summary>
    /// <remarks>The spellings <c>DateOnly</c>, <c>DateTime</c>, and <c>Guid</c> assume <c>System</c> is in scope.</remarks>
    /// <exception cref="NotSupportedException"><paramref name="name"/> is not a standard model data type identifier.</exception>
    public static (string Syntax, Type ClrType) ToCSharp(string name) =>
        name switch
        {
            String => ("string", typeof(string)),
            Int => ("int", typeof(int)),
            Long => ("long", typeof(long)),
            Decimal => ("decimal", typeof(decimal)),
            Bool => ("bool", typeof(bool)),
            Date => (nameof(DateOnly), typeof(DateOnly)),
            DateTime => (nameof(System.DateTime), typeof(System.DateTime)),
            Guid => (nameof(System.Guid), typeof(System.Guid)),
            _ => throw new NotSupportedException($"No C# mapping is defined for model data type '{name}'."),
        };

    /// <summary>Returns the TypeScript type spelling for the given model data type identifier.</summary>
    /// <remarks>
    /// <c>number</c> cannot preserve every <c>long</c> value or the precision of <c>decimal</c>.
    /// Both <c>date</c> and <c>datetime</c> map to JavaScript <c>Date</c> objects, not strings.
    /// This method does not convert values or specify a time zone for date-only or date/time values.
    /// </remarks>
    /// <exception cref="NotSupportedException"><paramref name="name"/> is not a standard model data type identifier.</exception>
    public static string ToTypeScript(string name) =>
        name switch
        {
            String or Guid => "string",
            Int or Long or Decimal => "number",
            Bool => "boolean",
            Date or DateTime => "Date",
            _ => throw new NotSupportedException($"No TypeScript mapping is defined for model data type '{name}'."),
        };
}
