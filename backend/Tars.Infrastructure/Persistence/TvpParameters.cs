using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlClient.Server;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

internal static class TvpParameters
{
    private static readonly SqlMetaData[] IntIdSchema =
    [
        new("Id", SqlDbType.Int)
    ];

    private static readonly SqlMetaData[] ChunkSchema =
    [
        new("ChunkIndex", SqlDbType.Int),
        new("SectionTitle", SqlDbType.NVarChar, 255),
        new("ChunkText", SqlDbType.NVarChar, -1),
        new("StartPage", SqlDbType.Int),
        new("EndPage", SqlDbType.Int),
        new("ImageIdsJson", SqlDbType.NVarChar, 500)
    ];

    private static readonly SqlMetaData[] DocImageSchema =
    [
        new("SortOrder", SqlDbType.Int),
        new("PageNumber", SqlDbType.Int),
        new("FigureOrder", SqlDbType.Int),
        new("SectionTitle", SqlDbType.NVarChar, 255),
        new("SectionFamily", SqlDbType.NVarChar, 255),
        new("Caption", SqlDbType.NVarChar, 500),
        new("ContentType", SqlDbType.NVarChar, 50),
        new("Width", SqlDbType.Int),
        new("Height", SqlDbType.Int),
        new("Sha256", SqlDbType.Char, 64),
        new("Content", SqlDbType.VarBinary, -1)
    ];

    public static SqlMapper.ICustomQueryParameter IntIdList(IEnumerable<int> ids)
    {
        var records = new List<SqlDataRecord>();
        foreach (var id in ids)
        {
            var r = new SqlDataRecord(IntIdSchema);
            r.SetInt32(0, id);
            records.Add(r);
        }
        return new StructuredParameter("dbo.IntIdList", records);
    }

    public static SqlMapper.ICustomQueryParameter ChunkInsertList(IReadOnlyList<ModuleDocChunk> chunks)
    {
        var records = new List<SqlDataRecord>(chunks.Count);
        foreach (var c in chunks)
        {
            var r = new SqlDataRecord(ChunkSchema);
            r.SetInt32(0, c.ChunkIndex);
            SetNullableString(r, 1, c.SectionTitle, 255);
            r.SetString(2, c.ChunkText);
            SetNullableInt(r, 3, c.StartPage);
            SetNullableInt(r, 4, c.EndPage);
            SetNullableString(r, 5, c.ImageIdsJson, 500);
            records.Add(r);
        }
        return new StructuredParameter("dbo.ChunkInsertTableType", records);
    }

    public static SqlMapper.ICustomQueryParameter DocImageInsertList(IReadOnlyList<ExtractedDocImage> images)
    {
        var records = new List<SqlDataRecord>(images.Count);
        for (var i = 0; i < images.Count; i++)
        {
            var img = images[i];
            var r = new SqlDataRecord(DocImageSchema);
            r.SetInt32(0, i);
            r.SetInt32(1, img.PageNumber);
            r.SetInt32(2, img.FigureOrder);
            SetNullableString(r, 3, img.SectionTitle, 255);
            SetNullableString(r, 4, img.SectionFamily, 255);
            SetNullableString(r, 5, img.Caption, 500);
            r.SetString(6, Cut(img.ContentType, 50));
            r.SetInt32(7, img.Width);
            r.SetInt32(8, img.Height);
            r.SetString(9, Cut(img.Sha256, 64));
            r.SetBytes(10, 0, img.Content, 0, img.Content.Length);
            records.Add(r);
        }
        return new StructuredParameter("dbo.DocImageInsertTableType", records);
    }

    private static void SetNullableString(SqlDataRecord r, int ordinal, string? value, int maxLen)
    {
        if (value is null) r.SetDBNull(ordinal);
        else r.SetString(ordinal, Cut(value, maxLen));
    }

    private static void SetNullableInt(SqlDataRecord r, int ordinal, int? value)
    {
        if (value is int v) r.SetInt32(ordinal, v);
        else r.SetDBNull(ordinal);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed class StructuredParameter(string typeName, IReadOnlyList<SqlDataRecord> rows) : SqlMapper.ICustomQueryParameter
    {
        public void AddParameter(IDbCommand command, string name)
        {
            var p = (SqlParameter)command.CreateParameter();
            p.ParameterName = name;
            p.SqlDbType = SqlDbType.Structured;
            p.TypeName = typeName;
            // SqlClient requires null (not an empty IEnumerable<SqlDataRecord>) when sending 0 TVP rows.
            p.Value = rows.Count == 0 ? null : rows;
            command.Parameters.Add(p);
        }
    }
}
