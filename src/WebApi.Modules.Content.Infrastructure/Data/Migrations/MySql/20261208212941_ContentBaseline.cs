using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Content.Infrastructure.Data.Migrations.MySql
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
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_articles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PublicId = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    PressId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CategoryId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Title = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    Body = table.Column<string>(type: "longtext", nullable: false),
                    SchemaId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false, defaultValue: "legacy.basic"),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    DocumentJson = table.Column<string>(type: "longtext", nullable: false), // no DEFAULT on a TEXT column in MySQL; the application always writes it
                    Type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false, defaultValue: "post.article"),
                    OwnerId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AcceptedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    AcceptedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AcceptedShiftId = table.Column<string>(type: "longtext", nullable: true),
                    AssigneeId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ReviewerAwaySince = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    WorkflowProjectId = table.Column<Guid>(type: "char(36)", nullable: true),
                    WorkflowProjectEnded = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    RunId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    RunProjectId = table.Column<Guid>(type: "char(36)", nullable: true),
                    RunKilledAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReviewerId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ApprovedVersion = table.Column<int>(type: "int", nullable: true),
                    ScheduledFor = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ScheduledBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ScheduledVersion = table.Column<int>(type: "int", nullable: true),
                    ScheduledByRun = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    ScheduledUrlPrefix = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    ScheduledUrlPattern = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    PublishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PublishedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    PublishedTitle = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    PublishedBody = table.Column<string>(type: "longtext", nullable: true),
                    PublishedDocumentJson = table.Column<string>(type: "longtext", nullable: true),
                    PublishedUrlPrefix = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    PublishedUrlPattern = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    FirstPublishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PublishedUpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "longtext", nullable: true),
                    TranslationsJson = table.Column<string>(type: "longtext", nullable: false), // no DEFAULT on a TEXT column in MySQL; the application always writes it
                    PublishedTranslationsJson = table.Column<string>(type: "longtext", nullable: true),
                    TransferredFromShift = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    ContentsSplit = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    CheckedTreeJson = table.Column<string>(type: "longtext", nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    RevisionKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    PublishedRevision = table.Column<int>(type: "int", nullable: true),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UnitPath = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_articles", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_asset_withdrawals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<Guid>(type: "char(36)", nullable: false),
                    FileVersion = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    WithdrawnBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    WithdrawnAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    State = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    OwnerId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Title = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UnitPath = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true),
                    OriginalsJson = table.Column<string>(type: "longtext", nullable: false),
                    ReinstatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ClosedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_asset_withdrawals", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_categories",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    NameEn = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false, defaultValue: ""), // as the squashed chain left it (UnitsAndCategories)
                    NameAr = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    TermId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_categories", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_contents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    NodeId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    FieldVersion = table.Column<int>(type: "int", nullable: false),
                    PostKind = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ValuesJson = table.Column<string>(type: "longtext", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    PressId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CategoryId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CategoryTermId = table.Column<int>(type: "int", nullable: true),
                    OriginPostId = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true),
                    SectionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    UnitPath = table.Column<string>(type: "varchar(512)", maxLength: 512, nullable: true),
                    AssigneeId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    CreatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Stage = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    AcceptedRevision = table.Column<int>(type: "int", nullable: true),
                    ReviewNote = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    ArchivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DueAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LockedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    LockRunId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    LockedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LockExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LockStamp = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_contents", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Type = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    ContentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: true),
                    Stage = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true),
                    PostState = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    By = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Detail = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_events", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_field_migration_runs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    FieldKey = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ToVersion = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    StartedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Reason = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Phase = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    ContentsDone = table.Column<int>(type: "int", nullable: false),
                    LastPostId = table.Column<int>(type: "int", nullable: false),
                    ContentsScanned = table.Column<int>(type: "int", nullable: false),
                    ContentsChanged = table.Column<int>(type: "int", nullable: false),
                    PostsScanned = table.Column<int>(type: "int", nullable: false),
                    PostsChanged = table.Column<int>(type: "int", nullable: false),
                    WarningCount = table.Column<int>(type: "int", nullable: false),
                    WarningsJson = table.Column<string>(type: "longtext", nullable: false),
                    DryRunJson = table.Column<string>(type: "longtext", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_field_migration_runs", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_integration_inbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_integration_inbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_integration_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "longtext", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_integration_outbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_pipelines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    DefinitionJson = table.Column<string>(type: "longtext", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_pipelines", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_body_backups",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PostVersion = table.Column<int>(type: "int", nullable: false),
                    ContentsJson = table.Column<string>(type: "longtext", nullable: false),
                    DocumentJson = table.Column<string>(type: "longtext", nullable: false),
                    PublishedDocumentJson = table.Column<string>(type: "longtext", nullable: true),
                    PublishedPinsJson = table.Column<string>(type: "longtext", nullable: true),
                    Body = table.Column<string>(type: "longtext", nullable: true),
                    PublishedBody = table.Column<string>(type: "longtext", nullable: true),
                    TranslationsJson = table.Column<string>(type: "longtext", nullable: false),
                    PublishedTranslationsJson = table.Column<string>(type: "longtext", nullable: true),
                    CreatedJson = table.Column<string>(type: "longtext", nullable: false),
                    MigratedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RevertedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_body_backups", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_kind_urls",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Kind = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Pattern = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_kind_urls", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_presses",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    ProcessingMinutes = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_presses", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_section_processing_times",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PressId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_section_processing_times", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_workflow_commands",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    CommandKey = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RequestHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Type = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    ContentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    SentBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    DecidedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    TaskId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_workflow_commands", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_workflow_settings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CommandsOnly = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_workflow_settings", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_article_history",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Actor = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    Detail = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    ActedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ArticleId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_article_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_article_history_content_articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_addresses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Culture = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    Prefix = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    IsLive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Since = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    RetiredAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_addresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_addresses_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_categories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    CategoryId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    TermId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_categories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_categories_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_contents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ContentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Required = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    PinnedRevision = table.Column<int>(type: "int", nullable: true),
                    ParentId = table.Column<Guid>(type: "char(36)", nullable: true),
                    InTray = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_contents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_contents_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_create_keys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    KeyHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    OwnerId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_create_keys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_create_keys_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_listing_concepts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    ConceptId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listing_concepts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listing_concepts_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_listing_languages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Language = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    SortAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listing_languages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listing_languages_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_listings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    SortAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ConceptsIndexed = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Language = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_listings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_listings_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_revisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: false),
                    By = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    State = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Title = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    SchemaId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false),
                    DocumentJson = table.Column<string>(type: "longtext", nullable: false),
                    ContentsJson = table.Column<string>(type: "longtext", nullable: true),
                    PinsJson = table.Column<string>(type: "longtext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_revisions_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_post_slugs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    Culture = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    Slug = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_post_slugs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_post_slugs_content_articles_PostId",
                        column: x => x.PostId,
                        principalTable: "content_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_history",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Actor = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    Action = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Stage = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Detail = table.Column<string>(type: "varchar(1100)", maxLength: 1100, nullable: true),
                    ActedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ContentId = table.Column<Guid>(type: "char(36)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_history_content_contents_ContentId",
                        column: x => x.ContentId,
                        principalTable: "content_contents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "content_revisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ContentId = table.Column<Guid>(type: "char(36)", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    FieldKey = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    FieldVersion = table.Column<int>(type: "int", nullable: false),
                    ValuesJson = table.Column<string>(type: "longtext", nullable: false),
                    By = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_revisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_content_revisions_content_contents_ContentId",
                        column: x => x.ContentId,
                        principalTable: "content_contents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_content_article_history_ArticleId",
                table: "content_article_history",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_AssigneeId",
                table: "content_articles",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_OwnerId",
                table: "content_articles",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_PublicId",
                table: "content_articles",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_PublishedUrlPrefix",
                table: "content_articles",
                column: "PublishedUrlPrefix");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_RunId",
                table: "content_articles",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_State_CategoryId",
                table: "content_articles",
                columns: new[] { "State", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_TenantId",
                table: "content_articles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_articles_UnitId",
                table: "content_articles",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_ItemId",
                table: "content_asset_withdrawals",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_PostId",
                table: "content_asset_withdrawals",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_content_asset_withdrawals_TenantId",
                table: "content_asset_withdrawals",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_PressId",
                table: "content_categories",
                column: "PressId");

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_PressId_TermId",
                table: "content_categories",
                columns: new[] { "PressId", "TermId" });

            migrationBuilder.CreateIndex(
                name: "IX_content_categories_TenantId",
                table: "content_categories",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_AssigneeId",
                table: "content_contents",
                column: "AssigneeId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_CategoryId",
                table: "content_contents",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_CategoryTermId",
                table: "content_contents",
                column: "CategoryTermId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockedBy",
                table: "content_contents",
                column: "LockedBy");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockExpiresAt",
                table: "content_contents",
                column: "LockExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_LockRunId",
                table: "content_contents",
                column: "LockRunId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_Stage_SectionId",
                table: "content_contents",
                columns: new[] { "Stage", "SectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_TenantId",
                table: "content_contents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_UnitId",
                table: "content_contents",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_content_contents_UpdatedAt",
                table: "content_contents",
                column: "UpdatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_content_events_At",
                table: "content_events",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_content_events_ContentId",
                table: "content_events",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_content_events_PostId",
                table: "content_events",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_content_events_TenantId",
                table: "content_events",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_field_migration_runs_TenantId",
                table: "content_field_migration_runs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_field_migration_runs_TenantId_FieldKey",
                table: "content_field_migration_runs",
                columns: new[] { "TenantId", "FieldKey" });

            migrationBuilder.CreateIndex(
                name: "IX_content_history_ContentId",
                table: "content_history",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_content_integration_inbox_ProcessedAt",
                table: "content_integration_inbox",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_content_integration_outbox_SentAt_OccurredAt",
                table: "content_integration_outbox",
                columns: new[] { "SentAt", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_content_pipelines_TenantId",
                table: "content_pipelines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_addresses_PostId_Culture_Prefix_Slug",
                table: "content_post_addresses",
                columns: new[] { "PostId", "Culture", "Prefix", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_addresses_Slug_Prefix",
                table: "content_post_addresses",
                columns: new[] { "Slug", "Prefix" });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_body_backups_TenantId",
                table: "content_post_body_backups",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_body_backups_TenantId_PostId",
                table: "content_post_body_backups",
                columns: new[] { "TenantId", "PostId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_categories_CategoryId",
                table: "content_post_categories",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_categories_PostId_CategoryId",
                table: "content_post_categories",
                columns: new[] { "PostId", "CategoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_categories_TermId",
                table: "content_post_categories",
                column: "TermId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_contents_ContentId",
                table: "content_post_contents",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_contents_PostId_ContentId",
                table: "content_post_contents",
                columns: new[] { "PostId", "ContentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_create_keys_KeyHash",
                table: "content_post_create_keys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_create_keys_PostId",
                table: "content_post_create_keys",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_create_keys_TenantId",
                table: "content_post_create_keys",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_kind_urls_TenantId",
                table: "content_post_kind_urls",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_kind_urls_TenantId_Kind",
                table: "content_post_kind_urls",
                columns: new[] { "TenantId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_ConceptId",
                table: "content_post_listing_concepts",
                column: "ConceptId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_PostId_ConceptId",
                table: "content_post_listing_concepts",
                columns: new[] { "PostId", "ConceptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_concepts_TenantId",
                table: "content_post_listing_concepts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_Language_SortAt",
                table: "content_post_listing_languages",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_PostId_Language",
                table: "content_post_listing_languages",
                columns: new[] { "PostId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listing_languages_TenantId",
                table: "content_post_listing_languages",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_ConceptsIndexed",
                table: "content_post_listings",
                column: "ConceptsIndexed");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_Language_SortAt",
                table: "content_post_listings",
                columns: new[] { "Language", "SortAt" });

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_PostId",
                table: "content_post_listings",
                column: "PostId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_SortAt",
                table: "content_post_listings",
                column: "SortAt");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_listings_TenantId",
                table: "content_post_listings",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_post_revisions_PostId_Revision",
                table: "content_post_revisions",
                columns: new[] { "PostId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_slugs_Culture_Slug",
                table: "content_post_slugs",
                columns: new[] { "Culture", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_post_slugs_PostId_Culture",
                table: "content_post_slugs",
                columns: new[] { "PostId", "Culture" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_presses_TenantId",
                table: "content_presses",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_revisions_ContentId_Revision",
                table: "content_revisions",
                columns: new[] { "ContentId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_section_processing_times_PressId_UnitId",
                table: "content_section_processing_times",
                columns: new[] { "PressId", "UnitId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_section_processing_times_TenantId",
                table: "content_section_processing_times",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_commands_PostId_CommandKey",
                table: "content_workflow_commands",
                columns: new[] { "PostId", "CommandKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_commands_TenantId",
                table: "content_workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_content_workflow_settings_TenantId",
                table: "content_workflow_settings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_article_history");

            migrationBuilder.DropTable(
                name: "content_asset_withdrawals");

            migrationBuilder.DropTable(
                name: "content_categories");

            migrationBuilder.DropTable(
                name: "content_events");

            migrationBuilder.DropTable(
                name: "content_field_migration_runs");

            migrationBuilder.DropTable(
                name: "content_history");

            migrationBuilder.DropTable(
                name: "content_integration_inbox");

            migrationBuilder.DropTable(
                name: "content_integration_outbox");

            migrationBuilder.DropTable(
                name: "content_pipelines");

            migrationBuilder.DropTable(
                name: "content_post_addresses");

            migrationBuilder.DropTable(
                name: "content_post_body_backups");

            migrationBuilder.DropTable(
                name: "content_post_categories");

            migrationBuilder.DropTable(
                name: "content_post_contents");

            migrationBuilder.DropTable(
                name: "content_post_create_keys");

            migrationBuilder.DropTable(
                name: "content_post_kind_urls");

            migrationBuilder.DropTable(
                name: "content_post_listing_concepts");

            migrationBuilder.DropTable(
                name: "content_post_listing_languages");

            migrationBuilder.DropTable(
                name: "content_post_listings");

            migrationBuilder.DropTable(
                name: "content_post_revisions");

            migrationBuilder.DropTable(
                name: "content_post_slugs");

            migrationBuilder.DropTable(
                name: "content_presses");

            migrationBuilder.DropTable(
                name: "content_revisions");

            migrationBuilder.DropTable(
                name: "content_section_processing_times");

            migrationBuilder.DropTable(
                name: "content_workflow_commands");

            migrationBuilder.DropTable(
                name: "content_workflow_settings");

            migrationBuilder.DropTable(
                name: "content_articles");

            migrationBuilder.DropTable(
                name: "content_contents");
        }
    }
}
