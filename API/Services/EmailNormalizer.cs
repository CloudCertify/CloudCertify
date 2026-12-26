using System.Diagnostics.CodeAnalysis;

namespace API.Services;

/// <summary>
/// The one form an email is stored and compared in: trimmed and lower-cased. Every email entering
/// the system goes through here, so "Ana@x.com" and "ana@x.com" are the same person.
/// </summary>
/// <example>EmailNormalizer.Normalize(" Ana@x.com "); // "ana@x.com"</example>
public static class EmailNormalizer
{
    [return: NotNullIfNotNull(nameof(email))]
    public static string? Normalize(string? email) => email?.Trim().ToLowerInvariant();
}
