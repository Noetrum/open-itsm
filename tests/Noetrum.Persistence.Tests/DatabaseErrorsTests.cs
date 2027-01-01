using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Noetrum.Persistence.Tests;

public sealed class DatabaseErrorsTests
{
    [Theory]
    [InlineData(PostgresErrorCodes.UniqueViolation, true, false)]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, false, true)]
    [InlineData(PostgresErrorCodes.NotNullViolation, false, false)]
    public void Violations_are_told_apart(string state, bool unique, bool foreignKey)
    {
        var exception = new DbUpdateException("Save failed", Error(state));

        Assert.Equal(unique, exception.IsUniqueViolation());
        Assert.Equal(foreignKey, exception.IsForeignKeyViolation());
    }

    [Fact]
    public void An_error_from_elsewhere_is_no_violation()
    {
        var exception = new DbUpdateException("Save failed", new TimeoutException());

        Assert.False(exception.IsUniqueViolation());
        Assert.False(exception.IsForeignKeyViolation());
        Assert.False(exception.Violates("ix_things_key"));
        Assert.Null(DatabaseErrors.CodeOf(exception));
    }

    [Fact]
    public void The_broken_constraint_is_matched_by_name()
    {
        var exception = new DbUpdateException("Save failed", Error(PostgresErrorCodes.UniqueViolation, "ix_things_key"));

        Assert.True(exception.Violates("ix_things_key"));
        Assert.False(exception.Violates("ix_things_name"));
    }

    [Theory]
    [InlineData(PostgresErrorCodes.CharacterNotInRepertoire, true)]
    [InlineData(PostgresErrorCodes.UntranslatableCharacter, true)]
    [InlineData(PostgresErrorCodes.UniqueViolation, false)]
    public void Unusable_text_is_recognised_when_saving_and_when_querying(string state, bool expected)
    {
        Assert.Equal(expected, DatabaseErrors.IsUnusableText(Error(state)));
        Assert.Equal(expected, DatabaseErrors.IsUnusableText(new DbUpdateException("Save failed", Error(state))));
    }

    [Fact]
    public void A_failed_save_is_recognised_however_it_is_wrapped()
    {
        var deadlock = Error(PostgresErrorCodes.DeadlockDetected);
        foreach (var failure in new Exception[] { deadlock, new DbUpdateException("Save failed", deadlock) })
        {
            Assert.True(DatabaseErrors.IsFailure(failure));
            Assert.True(DatabaseErrors.IsFailure(new InvalidOperationException("Likely due to a transient failure", failure)));
        }

        Assert.False(DatabaseErrors.IsFailure(new InvalidOperationException("A mistake of ours")));
        Assert.False(DatabaseErrors.IsFailure(new OperationCanceledException()));
        Assert.False(DatabaseErrors.IsFailure(new DbUpdateException("Save failed", Error(PostgresErrorCodes.CharacterNotInRepertoire))));
        Assert.False(DatabaseErrors.IsFailure(new DbUpdateException("Save failed", new UnusableTextException())));
    }

    private static PostgresException Error(string state, string? constraint = null) =>
        new("Refused", "ERROR", "ERROR", state, constraintName: constraint);
}
