using Noetrum.Expressions.Queries;
using Noetrum.Modules.Metadata.Contracts;

namespace Noetrum.Modules.Metadata.Tests;

public sealed class SearchFieldListsTests
{
    private static readonly SearchField[] Common = [new("priority", SearchFieldKind.Number, "priority"), new("assigneeId", SearchFieldKind.Person, "assignee")];

    private static readonly SearchField[] Catalog =
    [
        new("typeKey", SearchFieldKind.Choice, "type"),
        new("status", SearchFieldKind.Choice, "status"),
        new("ext.kind", SearchFieldKind.Text, "kind", "Type", "ext.kind"),
        new("ext.state_of", SearchFieldKind.Text, "state_of", "Status", "ext.state_of"),
        new("ext.priority", SearchFieldKind.Text, "priority", "Priority", "ext.priority"),
        new("requestedForId", SearchFieldKind.Person, "Requested for"),
        new("ext.approver", SearchFieldKind.Person, "approver"),
        new("ext.reviewers", SearchFieldKind.Group, "reviewers"),
    ];

    private static IEnumerable<string> Named(string name) =>
        Common.With(Catalog, mayReadPeople: true).Where(f => f.Names.Any(n => SearchText.Normalize(n) == SearchText.Normalize(name))).Select(f => f.Path);

    [Theory]
    [InlineData("type", "typeKey")]
    [InlineData("status", "status")]
    [InlineData("priority", "priority")]
    [InlineData("kind", "ext.kind")]
    [InlineData("ext.priority", "ext.priority")]
    public void An_added_field_cant_take_over_a_name_every_record_has(string name, string path) => Assert.Equal([path], Named(name));

    [Fact]
    public void Custom_person_and_group_fields_hide_names_from_people_who_cant_look_them_up()
    {
        Assert.Equal(["ext.approver", "ext.reviewers"], Common.With(Catalog, mayReadPeople: false).Where(f => f.HidesNames).Select(f => f.Path));
        Assert.DoesNotContain(Common.With(Catalog, mayReadPeople: true), f => f.HidesNames);
    }
}
