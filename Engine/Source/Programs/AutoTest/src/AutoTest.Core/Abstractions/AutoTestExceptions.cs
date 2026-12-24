namespace AutoTest.Core.Abstractions;

/// <summary>Base class for errors that are part of the public tool contract.</summary>
public class AutoTestException : Exception
{
    public AutoTestException(string message) : base(message) { }
    public AutoTestException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>The plan does not satisfy the schema or a component is misconfigured.</summary>
public class ConfigurationException : AutoTestException
{
    public ConfigurationException(string message) : base(message) { }
    public ConfigurationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>A command-line selector or filter cannot be satisfied.</summary>
public sealed class SelectionException : ConfigurationException
{
    public SelectionException(string message) : base(message) { }
}

/// <summary>A template cannot be rendered. The runner turns this into a failed step.</summary>
public sealed class TemplateException : AutoTestException
{
    public TemplateException(string message) : base(message) { }
    public TemplateException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>A step option is missing or has the wrong type. The runner turns this into an errored step.</summary>
public sealed class StepOptionException : AutoTestException
{
    public StepOptionException(string message) : base(message) { }
    public StepOptionException(string message, Exception innerException) : base(message, innerException) { }
}
