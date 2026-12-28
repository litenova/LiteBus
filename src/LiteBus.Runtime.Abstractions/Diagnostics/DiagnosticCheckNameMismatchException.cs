using System;

namespace LiteBus.Runtime.Abstractions.Diagnostics;

/// <summary>
///     Thrown when an <see cref="IDiagnosticCheck" /> reports a probe name that differs from its manifest descriptor.
/// </summary>
public sealed class DiagnosticCheckNameMismatchException : Exception
{
    /// <summary>
    ///     Creates the exception thrown when a diagnostic check reports a different probe name than its
    ///     manifest descriptor.
    /// </summary>
    /// <param name="implementationType">The diagnostic check implementation type.</param>
    /// <param name="descriptorName">The probe name recorded in the host manifest.</param>
    /// <param name="checkName">The probe name reported by the check instance.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="implementationType" />, <paramref name="descriptorName" />, or
    ///     <paramref name="checkName" /> is <see langword="null" />.
    /// </exception>
    public DiagnosticCheckNameMismatchException(Type implementationType, string descriptorName, string checkName)
        : base(BuildMessage(implementationType, descriptorName, checkName))
    {
        ImplementationType = implementationType;
        DescriptorName = descriptorName;
        CheckName = checkName;
    }

    /// <summary>
    ///     Type of the diagnostic check that reported the mismatched probe name.
    /// </summary>
    /// <value>The implementation type that reported <see cref="CheckName" /> instead of <see cref="DescriptorName" />.</value>
    public Type ImplementationType { get; }

    /// <summary>
    ///     Probe name recorded in the host manifest descriptor.
    /// </summary>
    /// <value>The name passed to <c>RegisterDiagnosticCheck</c> when the check was registered.</value>
    public string DescriptorName { get; }

    /// <summary>
    ///     Probe name reported by the check instance.
    /// </summary>
    /// <value>The <c>Name</c> value the check instance returned when it ran.</value>
    public string CheckName { get; }

    private static string BuildMessage(Type implementationType, string descriptorName, string checkName)
    {
        ArgumentNullException.ThrowIfNull(implementationType);
        ArgumentNullException.ThrowIfNull(descriptorName);
        ArgumentNullException.ThrowIfNull(checkName);

        return $"Diagnostic check '{implementationType.FullName ?? implementationType.Name}' reported probe name '{checkName}', " +
            $"but the host manifest registered '{descriptorName}'. Align IDiagnosticCheck.Name with RegisterDiagnosticCheck.";
    }
}
