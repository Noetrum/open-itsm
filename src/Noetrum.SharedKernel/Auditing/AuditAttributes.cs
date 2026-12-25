namespace Noetrum.SharedKernel.Auditing;

/// <summary>
/// Marks an entity whose creates, updates and deletes are written to the audit log in the same
/// transaction. Audited entities must use client-generated keys so the entry can reference them.
/// </summary>
/// <param name="entityType">Stable audit name, e.g. <c>metadata.type</c>. Never rename once released.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class AuditedAttribute(string entityType) : Attribute
{
    public string EntityType { get; } = entityType;
}

/// <summary>Excludes a property from audit entries entirely (e.g. derived or noisy values).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute;

/// <summary>Records that a property changed without storing its value (e.g. secrets, hashes).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditRedactAttribute : Attribute;
