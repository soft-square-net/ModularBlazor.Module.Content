namespace soft.square.net.WebApi.Modules.Content.UseCases;

/// <summary>
/// The content module's permissions. Standing grants (admins): <see cref="Author"/>, <see cref="Editor"/>,
/// <see cref="Manage"/>. Shift grants (written by the shifts module from the rota, valid only during the shift):
/// Manager → accept, assign, transfer, return; Desk → publish, return; Editor → review.
/// </summary>
public static class ContentPermissions
{
    public const string Author = "content.author";
    /// <summary>Standing editor of a category: may also publish a Post they wrote or reviewed (no second pair of eyes needed).</summary>
    public const string Editor = "content.editor";
    public const string Accept = "content.accept";
    public const string Assign = "content.assign";
    public const string Transfer = "content.transfer";
    public const string Return = "content.return";
    public const string Review = "content.review";
    public const string Publish = "content.publish";
    /// <summary>
    /// Publish or schedule a version although publish checks (SEO, ...) stop it, with a reason that the post's history keeps
    /// (the desk; granted by nobody by default). It adds to <see cref="Publish"/>, it does not replace it.
    /// </summary>
    public const string PublishOverride = "content.publish-override";
    /// <summary>Presses and categories.</summary>
    public const string Manage = "content.manage";
    /// <summary>Read the change feed of the whole tenant (workflow services: Elsa).</summary>
    public const string Events = "content.events";
    /// <summary>Publish the content pipeline (Elsa, or an admin), tenant-wide.</summary>
    public const string Pipeline = "content.pipeline";
    /// <summary>
    /// Put a post or a content in an Organization unit (the workflow's service client; granted to nobody else by default:
    /// the moderator's choice reaches Content through the workflow). While the workflow owns assignment
    /// (<c>Content:Newsroom:WorkflowOwnsAssignment</c>), accept, assign, transfer and return need it too.
    /// </summary>
    public const string UnitAssign = "content.unit.assign";

    /// <summary>
    /// Change rich text values: their words and bold, italic, underline and line breaks. A writer needs none of the two for
    /// their own work until it is submitted (<c>RichTextRights</c>).
    /// </summary>
    public const string RichTextBasic = "content.richtext.basic";
    /// <summary>Also links, headings (h2-h4), lists and quotes; implies <see cref="RichTextBasic"/>.</summary>
    public const string RichTextFull = "content.richtext.full";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Author, "Create Posts in a press or category (standing)."),
        new(Editor, "Standing editor of a category: may publish their own or self-reviewed Posts."),
        new(Accept, "Accept submissions into the shift's queue (shift Manager)."),
        new(Assign, "Assign queued Posts to an editor on shift (shift Manager)."),
        new(Transfer, "Hand unfinished review work to the next shift (shift Manager)."),
        new(Return, "Send a Post back to its author (shift Manager, Desk)."),
        new(Review, "Edit and approve Posts assigned to you (shift Editor)."),
        new(Publish, "Schedule and publish approved Posts (shift Desk)."),
        new(PublishOverride, "Publish or schedule a Post although publish checks (SEO, ...) stop it, with a reason kept in its history."),
        new(Manage, "Manage presses and categories."),
        new(Events, "Read the change feed of posts and contents (workflow services), tenant-wide."),
        new(Pipeline, "Publish the content pipeline: stages and actions (workflow services, admins), tenant-wide."),
        new(UnitAssign, "Put posts and contents in an Organization unit, and assign work while the workflow owns assignment (the workflow's service client only)."),
        new(RichTextBasic, "Change rich text: words, bold, italic, underline and line breaks (links, headings, lists and quotes stay as they are)."),
        new(RichTextFull, "Change all formatting of rich text, links, headings, lists and quotes included (implies basic).")
    ];
}
