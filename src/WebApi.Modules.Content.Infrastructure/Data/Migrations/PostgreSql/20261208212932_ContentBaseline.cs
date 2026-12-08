using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class ContentBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The squash of InitialContent … FieldMigrationRuns (see Data/SquashedMigrations.cs): the same schema the chain
            // built. Hand-kept from the chain where it differs from the model: the column defaults its AddColumn steps left
            // on existing columns (ContentsSplit, Revision, ScheduledByRun, WorkflowProjectEnded, LockStamp, InTray, and the
            // engine notes below), so a new tenant's tables match an upgraded tenant's exactly.
            migrationBuilder.EnsureSchema(
                name: "content");

            migrationBuilder.CreateTable(
                name: "articles",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PublicId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PressId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CategoryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false),
                    SchemaId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, defaultValue: "legacy.basic"),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    DocumentJson = table.Column<string>(type: "text", nullable: false, defaultValue: "{}"),
                    Type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "post.article"),
                    OwnerId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcceptedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AcceptedShiftId = table.Column<string>(type: "text", nullable: true),
                    AssigneeId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ReviewerAwaySince = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    WorkflowProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkflowProjectEnded = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RunProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    RunKilledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReviewerId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ApprovedVersion = table.Column<int>(type: "integer", nullable: true),
                    ScheduledFor = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ScheduledBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ScheduledVersion = table.Column<int>(type: "integer", nullable: true),
                    ScheduledByRun = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    ScheduledUrlPrefix = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ScheduledUrlPattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PublishedTitle = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    PublishedBody = table.Column<string>(type: "text", nullable: true),
                    PublishedDocumentJson = table.Column<string>(type: "text", nullable: true),
                    PublishedUrlPrefix = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PublishedUrlPattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FirstPublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedUpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "text", nullable: true),
                    TranslationsJson = table.Column<string>(type: "text", nullable: false, defaultValue: "[]"),
                    PublishedTranslationsJson = table.Column<string>(type: "text", nullable: true),
                    TransferredFromShift = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ContentsSplit = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    CheckedTreeJson = table.Column<string>(type: "text", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    RevisionKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PublishedRevision = table.Column<int>(type: "integer", nullable: true),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    UnitPath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_articles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "asset_withdrawals",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    FileVersion = table.Column<int>(type: "integer", nullable: true),
                    Reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WithdrawnBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    WithdrawnAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    UnitPath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    OriginalsJson = table.Column<string>(type: "text", nullable: false),
                    ReinstatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ClosedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asset_withdrawals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "categories",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NameEn = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NameAr = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TermId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "contents",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NodeId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    FieldVersion = table.Column<int>(type: "integer", nullable: false),
                    PostKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ValuesJson = table.Column<string>(type: "text", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    PressId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CategoryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CategoryTermId = table.Column<int>(type: "integer", nullable: true),
                    OriginPostId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SectionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    UnitPath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    AssigneeId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Stage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AcceptedRevision = table.Column<int>(type: "integer", nullable: true),
                    ReviewNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LockRunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LockedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockStamp = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "events",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: true),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: true),
                    Stage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    PostState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    By = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_events", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "field_migration_runs",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ToVersion = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StartedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Phase = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ContentsDone = table.Column<int>(type: "integer", nullable: false),
                    LastPostId = table.Column<int>(type: "integer", nullable: false),
                    ContentsScanned = table.Column<int>(type: "integer", nullable: false),
                    ContentsChanged = table.Column<int>(type: "integer", nullable: false),
                    PostsScanned = table.Column<int>(type: "integer", nullable: false),
                    PostsChanged = table.Column<int>(type: "integer", nullable: false),
                    WarningCount = table.Column<int>(type: "integer", nullable: false),
                    WarningsJson = table.Column<string>(type: "text", nullable: false),
                    DryRunJson = table.Column<string>(type: "text", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_field_migration_runs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "integration_inbox",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_inbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "integration_outbox",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "text", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_outbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "pipelines",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    DefinitionJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pipelines", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "post_body_backups",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    PostVersion = table.Column<int>(type: "integer", nullable: false),
                    ContentsJson = table.Column<string>(type: "text", nullable: false),
                    DocumentJson = table.Column<string>(type: "text", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "text", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "text", nullable: true),
                    Body = table.Column<string>(type: "text", nullable: true),
                    PublishedBody = table.Column<string>(type: "text", nullable: true),
                    TranslationsJson = table.Column<string>(type: "text", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "text", nullable: true),
                    CreatedJson = table.Column<string>(type: "text", nullable: false),
                    MigratedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevertedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_body_backups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "post_kind_urls",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Pattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_kind_urls", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "presses",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProcessingMinutes = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_presses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "section_processing_times",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    Minutes = table.Column<int>(type: "integer", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_section_processing_times", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_commands",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    CommandKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: true),
                    SentBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TaskId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_commands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_settings",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommandsOnly = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_settings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "article_history",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Actor = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ActedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ArticleId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_article_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_article_history_articles_ArticleId",
                        column: x => x.ArticleId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_addresses",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Culture = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                    Prefix = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsLive = table.Column<bool>(type: "boolean", nullable: false),
                    Since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RetiredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_addresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_addresses_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_categories",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    CategoryId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TermId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_categories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_categories_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_contents",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Required = table.Column<bool>(type: "boolean", nullable: false),
                    PinnedRevision = table.Column<int>(type: "integer", nullable: true),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    InTray = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_contents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_contents_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_create_keys",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_create_keys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_create_keys_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_listing_concepts",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    ConceptId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listing_concepts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listing_concepts_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_listing_languages",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listing_languages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listing_languages_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_listings",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    SortAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConceptsIndexed = table.Column<bool>(type: "boolean", nullable: false),
                    Language = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_listings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_listings_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_revisions",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    By = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SchemaId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    DocumentJson = table.Column<string>(type: "text", nullable: false),
                    ContentsJson = table.Column<string>(type: "text", nullable: true),
                    PinsJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_revisions_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "post_slugs",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PostId = table.Column<int>(type: "integer", nullable: false),
                    Culture = table.Column<string>(type: "character varying(35)", maxLength: 35, nullable: false),
                    Slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_post_slugs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_post_slugs_articles_PostId",
                        column: x => x.PostId,
                        principalSchema: "content",
                        principalTable: "articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "content_history",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Actor = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Stage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Detail = table.Column<string>(type: "character varying(1100)", maxLength: 1100, nullable: true),
                    ActedBy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_history_contents_ContentId",
                        column: x => x.ContentId,
                        principalSchema: "content",
                        principalTable: "contents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "content_revisions",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    FieldKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    FieldVersion = table.Column<int>(type: "integer", nullable: false),
                    ValuesJson = table.Column<string>(type: "text", nullable: false),
                    By = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_revisions_contents_ContentId",
                        column: x => x.ContentId,
                        principalSchema: "content",
                        principalTable: "contents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_article_history_ArticleId",
                schema: "content",
                table: "article_history",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_articles_AssigneeId",
                schema: "content",
                table: "articles",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_articles_OwnerId",
                schema: "content",
                table: "articles",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_articles_PublicId",
                schema: "content",
                table: "articles",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_articles_PublishedUrlPrefix",
                schema: "content",
                table: "articles",
                column: "PublishedUrlPrefix");

            migrationBuilder.CreateIndex(
                name: "IX_articles_RunId",
                schema: "content",
                table: "articles",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_articles_State_CategoryId",
                schema: "content",
                table: "articles",
                columns: new[] { "State", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_articles_TenantId",
                schema: "content",
                table: "articles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_articles_UnitId",
                schema: "content",
                table: "articles",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_asset_withdrawals_ItemId",
                schema: "content",
                table: "asset_withdrawals",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_asset_withdrawals_PostId",
                schema: "content",
                table: "asset_withdrawals",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_asset_withdrawals_TenantId",
                schema: "content",
                table: "asset_withdrawals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_categories_PressId",
                schema: "content",
                table: "categories",
                column: "PressId");

            migrationBuilder.CreateIndex(
                name: "IX_categories_PressId_TermId",
                schema: "content",
                table: "categories",
                columns: new[] { "PressId", "TermId" });

            migrationBuilder.CreateIndex(
                name: "IX_categories_TenantId",
                schema: "content",
                table: "categories",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_history_ContentId",
                schema: "content",
                table: "content_history",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_content_revisions_ContentId_Revision",
                schema: "content",
                table: "content_revisions",
                columns: new[] { "ContentId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_contents_AssigneeId",
                schema: "content",
                table: "contents",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_CategoryId",
                schema: "content",
                table: "contents",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_CategoryTermId",
                schema: "content",
                table: "contents",
                column: "CategoryTermId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockedBy",
                schema: "content",
                table: "contents",
                column: "LockedBy");

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockExpiresAt",
                schema: "content",
                table: "contents",
                column: "LockExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_contents_LockRunId",
                schema: "content",
                table: "contents",
                column: "LockRunId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_Stage_SectionId",
                schema: "content",
                table: "contents",
                columns: new[] { "Stage", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_contents_TenantId",
                schema: "content",
                table: "contents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_UnitId",
                schema: "content",
                table: "contents",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_contents_UpdatedAt",
                schema: "content",
                table: "contents",
                column: "UpdatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_events_At",
                schema: "content",
                table: "events",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_events_ContentId",
                schema: "content",
                table: "events",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_events_PostId",
                schema: "content",
                table: "events",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_events_TenantId",
                schema: "content",
                table: "events",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_field_migration_runs_TenantId",
                schema: "content",
                table: "field_migration_runs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_field_migration_runs_TenantId_FieldKey",
                schema: "content",
                table: "field_migration_runs",
                columns: new[] { "TenantId", "FieldKey" });

            migrationBuilder.CreateIndex(
                name: "IX_integration_inbox_ProcessedAt",
                schema: "content",
                table: "integration_inbox",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_integration_outbox_SentAt_OccurredAt",
                schema: "content",
                table: "integration_outbox",
                columns: new[] { "SentAt", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_pipelines_TenantId",
                schema: "content",
                table: "pipelines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_addresses_PostId_Culture_Prefix_Slug",
                schema: "content",
                table: "post_addresses",
                columns: new[] { "PostId", "Culture", "Prefix", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_addresses_Slug_Prefix",
                schema: "content",
                table: "post_addresses",
                columns: new[] { "Slug", "Prefix" });

            migrationBuilder.CreateIndex(
                name: "IX_post_body_backups_TenantId",
                schema: "content",
                table: "post_body_backups",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_body_backups_TenantId_PostId",
                schema: "content",
                table: "post_body_backups",
                columns: new[] { "TenantId", "PostId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_categories_CategoryId",
                schema: "content",
                table: "post_categories",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_post_categories_PostId_CategoryId",
                schema: "content",
                table: "post_categories",
                columns: new[] { "PostId", "CategoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_categories_TermId",
                schema: "content",
                table: "post_categories",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "IX_post_contents_ContentId",
                schema: "content",
                table: "post_contents",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_post_contents_PostId_ContentId",
                schema: "content",
                table: "post_contents",
                columns: new[] { "PostId", "ContentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_create_keys_KeyHash",
                schema: "content",
                table: "post_create_keys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_create_keys_PostId",
                schema: "content",
                table: "post_create_keys",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_post_create_keys_TenantId",
                schema: "content",
                table: "post_create_keys",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_urls_TenantId",
                schema: "content",
                table: "post_kind_urls",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_kind_urls_TenantId_Kind",
                schema: "content",
                table: "post_kind_urls",
                columns: new[] { "TenantId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_ConceptId",
                schema: "content",
                table: "post_listing_concepts",
                column: "ConceptId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_PostId_ConceptId",
                schema: "content",
                table: "post_listing_concepts",
                columns: new[] { "PostId", "ConceptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_concepts_TenantId",
                schema: "content",
                table: "post_listing_concepts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_Language_SortAt",
                schema: "content",
                table: "post_listing_languages",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_PostId_Language",
                schema: "content",
                table: "post_listing_languages",
                columns: new[] { "PostId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listing_languages_TenantId",
                schema: "content",
                table: "post_listing_languages",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_ConceptsIndexed",
                schema: "content",
                table: "post_listings",
                column: "ConceptsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_Language_SortAt",
                schema: "content",
                table: "post_listings",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_PostId",
                schema: "content",
                table: "post_listings",
                column: "PostId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_SortAt",
                schema: "content",
                table: "post_listings",
                column: "SortAt");

            migrationBuilder.CreateIndex(
                name: "IX_post_listings_TenantId",
                schema: "content",
                table: "post_listings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_post_revisions_PostId_Revision",
                schema: "content",
                table: "post_revisions",
                columns: new[] { "PostId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_slugs_Culture_Slug",
                schema: "content",
                table: "post_slugs",
                columns: new[] { "Culture", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_post_slugs_PostId_Culture",
                schema: "content",
                table: "post_slugs",
                columns: new[] { "PostId", "Culture" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_presses_TenantId",
                schema: "content",
                table: "presses",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_section_processing_times_PressId_UnitId",
                schema: "content",
                table: "section_processing_times",
                columns: new[] { "PressId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_section_processing_times_TenantId",
                schema: "content",
                table: "section_processing_times",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_PostId_CommandKey",
                schema: "content",
                table: "workflow_commands",
                columns: new[] { "PostId", "CommandKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_TenantId",
                schema: "content",
                table: "workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_settings_TenantId",
                schema: "content",
                table: "workflow_settings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "article_history",
                schema: "content");

            migrationBuilder.DropTable(
                name: "asset_withdrawals",
                schema: "content");

            migrationBuilder.DropTable(
                name: "categories",
                schema: "content");

            migrationBuilder.DropTable(
                name: "content_history",
                schema: "content");

            migrationBuilder.DropTable(
                name: "content_revisions",
                schema: "content");

            migrationBuilder.DropTable(
                name: "events",
                schema: "content");

            migrationBuilder.DropTable(
                name: "field_migration_runs",
                schema: "content");

            migrationBuilder.DropTable(
                name: "integration_inbox",
                schema: "content");

            migrationBuilder.DropTable(
                name: "integration_outbox",
                schema: "content");

            migrationBuilder.DropTable(
                name: "pipelines",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_addresses",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_body_backups",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_categories",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_contents",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_create_keys",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_kind_urls",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_listing_concepts",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_listing_languages",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_listings",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_revisions",
                schema: "content");

            migrationBuilder.DropTable(
                name: "post_slugs",
                schema: "content");

            migrationBuilder.DropTable(
                name: "presses",
                schema: "content");

            migrationBuilder.DropTable(
                name: "section_processing_times",
                schema: "content");

            migrationBuilder.DropTable(
                name: "workflow_commands",
                schema: "content");

            migrationBuilder.DropTable(
                name: "workflow_settings",
                schema: "content");

            migrationBuilder.DropTable(
                name: "contents",
                schema: "content");

            migrationBuilder.DropTable(
                name: "articles",
                schema: "content");
        }
    }
}
