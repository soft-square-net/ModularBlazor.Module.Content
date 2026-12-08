using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Data;

namespace soft.square.net.WebApi.Modules.Content.MigrationTests;

/// <summary>
/// The module's schema as the engine's catalog describes it, as sorted text lines: tables, columns (type, length,
/// nullability, default, identity), keys, indexes, foreign keys and checks. Two databases with the same dump have the same
/// schema; names the engine generates (Oracle's SYS_ constraints, LOB indexes, identity sequences and the hidden columns of
/// function-based indexes, SQL Server's default-constraint names) are left out or replaced by what they stand for, since
/// they differ between any two databases. Used to check a squash: a database migrated with the old chain and one created
/// by the baseline must dump the same (<c>SquashCheckDumpsTheSchemaWhenAsked</c>).
/// </summary>
public static partial class SchemaDump
{
    public static async Task<string> DumpAsync(DbContext context, DatabaseProvider provider, CancellationToken ct)
    {
        var queries = provider switch
        {
            DatabaseProvider.PostgreSql => PostgreSql,
            DatabaseProvider.SqlServer => SqlServer,
            DatabaseProvider.MySql => MySql,
            DatabaseProvider.Oracle => Oracle,
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
        var lines = new List<string>();
        var connection = context.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            foreach (var (kind, sql) in queries)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = sql;
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) lines.Add(OracleIdentity().Replace(kind + " | " + Row(reader), "<identity sequence>"));
            }
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
        lines.Sort(StringComparer.Ordinal);
        return string.Join('\n', lines) + '\n';
    }

    /// <summary>An Oracle identity column's default, <c>"OWNER"."ISEQ$$_73736".nextval</c>: a sequence the engine names.</summary>
    [GeneratedRegex("""("[A-Z0-9_$#]+"\.)?"ISEQ\$\$_\d+"\.nextval""")]
    private static partial Regex OracleIdentity();

    private static string Row(DbDataReader reader)
    {
        var text = new StringBuilder();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            if (i > 0) text.Append(" | ");
            text.Append(reader.IsDBNull(i) ? "∅" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)?.Trim());
        }
        return text.ToString();
    }

    private static readonly (string, string)[] PostgreSql =
    [
        ("table", "SELECT table_name FROM information_schema.tables WHERE table_schema = 'content'"),
        ("column", """
            SELECT table_name, column_name, data_type, udt_name, character_maximum_length, numeric_precision, numeric_scale,
                   datetime_precision, is_nullable, column_default, is_identity, identity_generation, collation_name
            FROM information_schema.columns WHERE table_schema = 'content'
            """),
        ("index", "SELECT tablename, indexname, indexdef FROM pg_indexes WHERE schemaname = 'content'"),
        ("constraint", """
            SELECT c.conrelid::regclass::text, c.conname, c.contype, pg_get_constraintdef(c.oid)
            FROM pg_constraint c WHERE c.connamespace = 'content'::regnamespace
            """),
        ("sequence", "SELECT sequence_name, data_type, start_value, increment FROM information_schema.sequences WHERE sequence_schema = 'content'"),
    ];

    private static readonly (string, string)[] SqlServer =
    [
        ("table", "SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'content'"),
        ("column", """
            SELECT c.TABLE_NAME, c.COLUMN_NAME, c.DATA_TYPE, c.CHARACTER_MAXIMUM_LENGTH, c.NUMERIC_PRECISION, c.NUMERIC_SCALE,
                   c.DATETIME_PRECISION, c.IS_NULLABLE, c.COLUMN_DEFAULT, c.COLLATION_NAME,
                   COLUMNPROPERTY(OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)), c.COLUMN_NAME, 'IsIdentity')
            FROM INFORMATION_SCHEMA.COLUMNS c WHERE c.TABLE_SCHEMA = 'content'
            """),
        ("index", """
            SELECT t.name, i.name, i.type_desc, i.is_unique, i.is_primary_key, i.is_unique_constraint, i.filter_definition,
                   STRING_AGG(c.name + CASE WHEN ic.is_descending_key = 1 THEN ' DESC' ELSE '' END
                              + CASE WHEN ic.is_included_column = 1 THEN ' INCLUDED' ELSE '' END, ',')
                       WITHIN GROUP (ORDER BY ic.is_included_column, ic.key_ordinal, c.name)
            FROM sys.indexes i
            JOIN sys.tables t ON t.object_id = i.object_id
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE SCHEMA_NAME(t.schema_id) = 'content'
            GROUP BY t.name, i.name, i.type_desc, i.is_unique, i.is_primary_key, i.is_unique_constraint, i.filter_definition
            """),
        ("foreign-key", """
            SELECT OBJECT_NAME(f.parent_object_id), f.name, OBJECT_NAME(f.referenced_object_id), f.delete_referential_action_desc,
                   f.update_referential_action_desc,
                   STRING_AGG(pc.name + '->' + rc.name, ',') WITHIN GROUP (ORDER BY fc.constraint_column_id)
            FROM sys.foreign_keys f
            JOIN sys.foreign_key_columns fc ON fc.constraint_object_id = f.object_id
            JOIN sys.columns pc ON pc.object_id = fc.parent_object_id AND pc.column_id = fc.parent_column_id
            JOIN sys.columns rc ON rc.object_id = fc.referenced_object_id AND rc.column_id = fc.referenced_column_id
            WHERE SCHEMA_NAME(f.schema_id) = 'content'
            GROUP BY f.parent_object_id, f.name, f.referenced_object_id, f.delete_referential_action_desc, f.update_referential_action_desc
            """),
        ("check", "SELECT OBJECT_NAME(parent_object_id), name, definition FROM sys.check_constraints WHERE SCHEMA_NAME(schema_id) = 'content'"),
    ];

    private static readonly (string, string)[] MySql =
    [
        ("table", "SELECT TABLE_NAME, ENGINE, TABLE_COLLATION FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()"),
        ("column", """
            SELECT TABLE_NAME, COLUMN_NAME, COLUMN_TYPE, IS_NULLABLE, COLUMN_DEFAULT, EXTRA, CHARACTER_SET_NAME, COLLATION_NAME
            FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()
            """),
        ("index", """
            SELECT TABLE_NAME, INDEX_NAME, NON_UNIQUE, INDEX_TYPE,
                   GROUP_CONCAT(CONCAT(COLUMN_NAME, IFNULL(CONCAT('(', SUB_PART, ')'), ''), IF(COLLATION = 'D', ' DESC', ''))
                                ORDER BY SEQ_IN_INDEX SEPARATOR ',')
            FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE()
            GROUP BY TABLE_NAME, INDEX_NAME, NON_UNIQUE, INDEX_TYPE
            """),
        ("foreign-key", """
            SELECT k.TABLE_NAME, k.CONSTRAINT_NAME, k.REFERENCED_TABLE_NAME, r.DELETE_RULE, r.UPDATE_RULE,
                   GROUP_CONCAT(CONCAT(k.COLUMN_NAME, '->', k.REFERENCED_COLUMN_NAME) ORDER BY k.ORDINAL_POSITION SEPARATOR ',')
            FROM information_schema.KEY_COLUMN_USAGE k
            JOIN information_schema.REFERENTIAL_CONSTRAINTS r
              ON r.CONSTRAINT_SCHEMA = k.CONSTRAINT_SCHEMA AND r.CONSTRAINT_NAME = k.CONSTRAINT_NAME
            WHERE k.TABLE_SCHEMA = DATABASE() AND k.REFERENCED_TABLE_NAME IS NOT NULL
            GROUP BY k.TABLE_NAME, k.CONSTRAINT_NAME, k.REFERENCED_TABLE_NAME, r.DELETE_RULE, r.UPDATE_RULE
            """),
        ("check", "SELECT CONSTRAINT_NAME, CHECK_CLAUSE FROM information_schema.CHECK_CONSTRAINTS WHERE CONSTRAINT_SCHEMA = DATABASE()"),
    ];

    private static readonly (string, string)[] Oracle =
    [
        ("table", "SELECT TABLE_NAME FROM USER_TABLES"),
        ("column", """
            SELECT TABLE_NAME, COLUMN_NAME, DATA_TYPE, DATA_LENGTH, CHAR_LENGTH, CHAR_USED, DATA_PRECISION, DATA_SCALE, NULLABLE,
                   DATA_DEFAULT_VC, IDENTITY_COLUMN, DEFAULT_ON_NULL, VIRTUAL_COLUMN
            FROM USER_TAB_COLS WHERE HIDDEN_COLUMN = 'NO'
            """),
        ("index", """
            SELECT i.TABLE_NAME, i.INDEX_NAME, i.INDEX_TYPE, i.UNIQUENESS,
                   LISTAGG(COALESCE(h.DATA_DEFAULT_VC, c.COLUMN_NAME) || CASE WHEN c.DESCEND = 'DESC' THEN ' DESC' END, ',')
                       WITHIN GROUP (ORDER BY c.COLUMN_POSITION)
            FROM USER_INDEXES i
            JOIN USER_IND_COLUMNS c ON c.INDEX_NAME = i.INDEX_NAME
            LEFT JOIN USER_TAB_COLS h ON h.TABLE_NAME = c.TABLE_NAME AND h.COLUMN_NAME = c.COLUMN_NAME AND h.HIDDEN_COLUMN = 'YES'
            WHERE i.INDEX_TYPE <> 'LOB'
            GROUP BY i.TABLE_NAME, i.INDEX_NAME, i.INDEX_TYPE, i.UNIQUENESS
            """),
        ("constraint", """
            SELECT c.TABLE_NAME, c.CONSTRAINT_NAME, c.CONSTRAINT_TYPE, c.R_CONSTRAINT_NAME, c.DELETE_RULE, c.SEARCH_CONDITION_VC,
                   LISTAGG(cc.COLUMN_NAME, ',') WITHIN GROUP (ORDER BY cc.POSITION)
            FROM USER_CONSTRAINTS c
            LEFT JOIN USER_CONS_COLUMNS cc ON cc.CONSTRAINT_NAME = c.CONSTRAINT_NAME
            WHERE c.GENERATED = 'USER NAME'
            GROUP BY c.TABLE_NAME, c.CONSTRAINT_NAME, c.CONSTRAINT_TYPE, c.R_CONSTRAINT_NAME, c.DELETE_RULE, c.SEARCH_CONDITION_VC
            """),
    ];
}
