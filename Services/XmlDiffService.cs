using System.Globalization;
using System.Xml.Linq;
using EContractHub.Models.ViewModels;
using Microsoft.AspNetCore.Hosting;

namespace EContractHub.Services;

/// <summary>
/// Service so sánh 2 phiên bản XML hợp đồng (V1 và V2) bằng XDocument,
/// trả về chi tiết thay đổi theo 4 trạng thái: Added, Modified, Removed, Unchanged.
/// </summary>
public class XmlDiffService
{
    private static readonly XNamespace ContractNs = XmlValidationService.TargetNamespace;

    private static readonly (string FieldName, string Label)[] MetadataFields =
    {
        ("Title", "Tiêu đề hợp đồng"),
        ("ContractType", "Loại hợp đồng"),
        ("EffectiveDate", "Ngày hiệu lực"),
        ("ExpirationDate", "Ngày hết hạn"),
        ("TotalValue", "Giá trị hợp đồng"),
        ("Currency", "Đơn vị tiền tệ"),
        ("Status", "Trạng thái"),
        ("CurrentVersion", "Phiên bản")
    };

    private static readonly (string FieldName, string Label)[] PartyFields =
    {
        ("OrganizationName", "Tên tổ chức / doanh nghiệp"),
        ("TaxCode", "Mã số thuế / Số CCCD"),
        ("Representative", "Họ tên / Người đại diện"),
        ("Position", "Chức vụ"),
        ("Address", "Địa chỉ"),
        ("Email", "Email"),
        ("Phone", "Số điện thoại")
    };

    private readonly IWebHostEnvironment _env;

    public XmlDiffService(IWebHostEnvironment env)
    {
        _env = env;
    }

    /// <summary>
    /// So sánh 2 file XML hợp đồng (phiên bản cũ và phiên bản mới) bằng XDocument.
    /// </summary>
    public ContractDiffResult CompareXmlFiles(string oldXmlPath, string newXmlPath)
    {
        var resolvedOld = ResolveFullPath(oldXmlPath);
        var resolvedNew = ResolveFullPath(newXmlPath);

        if (!File.Exists(resolvedOld))
        {
            throw new FileNotFoundException($"Không tìm thấy tệp XML phiên bản cũ: {oldXmlPath}", resolvedOld);
        }

        if (!File.Exists(resolvedNew))
        {
            throw new FileNotFoundException($"Không tìm thấy tệp XML phiên bản mới: {newXmlPath}", resolvedNew);
        }

        var oldDoc = XDocument.Load(resolvedOld);
        var newDoc = XDocument.Load(resolvedNew);

        var result = CompareXDocuments(oldDoc, newDoc);
        result.OldFilePath = oldXmlPath;
        result.NewFilePath = newXmlPath;
        return result;
    }

    /// <summary>
    /// So sánh 2 đối tượng XDocument (V1 và V2) cho Metadata, Parties (SideA/SideB) và từng Clause.
    /// </summary>
    public static ContractDiffResult CompareXDocuments(XDocument oldDoc, XDocument newDoc)
    {
        ArgumentNullException.ThrowIfNull(oldDoc);
        ArgumentNullException.ThrowIfNull(newDoc);

        var oldRoot = oldDoc.Root ?? throw new InvalidOperationException("Tài liệu XML cũ không có thẻ gốc <Contract>.");
        var newRoot = newDoc.Root ?? throw new InvalidOperationException("Tài liệu XML mới không có thẻ gốc <Contract>.");

        var oldMeta = oldRoot.Element(ContractNs + "Metadata");
        var newMeta = newRoot.Element(ContractNs + "Metadata");

        var result = new ContractDiffResult
        {
            ContractId = newMeta?.Element(ContractNs + "ContractId")?.Value
                         ?? oldMeta?.Element(ContractNs + "ContractId")?.Value
                         ?? string.Empty,
            OldVersion = ParseInt(oldMeta?.Element(ContractNs + "CurrentVersion")?.Value, 1),
            NewVersion = ParseInt(newMeta?.Element(ContractNs + "CurrentVersion")?.Value, 1)
        };

        // 1. So sánh Metadata
        result.MetadataDiffs = CompareElementFields("Metadata", oldMeta, newMeta, MetadataFields);

        // 2. So sánh Parties (SideA và SideB — gồm cả thuộc tính partyType, roleLabel)
        var oldParties = oldRoot.Element(ContractNs + "Parties");
        var newParties = newRoot.Element(ContractNs + "Parties");

        result.SideADiffs = ComparePartyElements(
            "SideA",
            oldParties?.Element(ContractNs + "SideA"),
            newParties?.Element(ContractNs + "SideA"));

        result.SideBDiffs = ComparePartyElements(
            "SideB",
            oldParties?.Element(ContractNs + "SideB"),
            newParties?.Element(ContractNs + "SideB"));

        // 3. So sánh từng điều khoản <Clause>
        result.ClauseDiffs = CompareClauses(
            oldRoot.Element(ContractNs + "Clauses"),
            newRoot.Element(ContractNs + "Clauses"));

        return result;
    }

    private static List<FieldDiffItem> ComparePartyElements(
        string sectionName,
        XElement? oldParty,
        XElement? newParty)
    {
        var diffs = new List<FieldDiffItem>();

        static string FormatPartyType(XElement? el)
        {
            var raw = el?.Attribute("partyType")?.Value?.Trim();
            return string.Equals(raw, "Individual", StringComparison.OrdinalIgnoreCase)
                ? "Cá nhân"
                : "Tổ chức / Doanh nghiệp";
        }

        var oldType = FormatPartyType(oldParty);
        var newType = FormatPartyType(newParty);
        diffs.Add(new FieldDiffItem
        {
            Section = sectionName,
            FieldName = "PartyType",
            FieldLabel = "Loại chủ thể",
            OldValue = oldType,
            NewValue = newType,
            Status = string.Equals(oldType, newType, StringComparison.Ordinal) ? DiffStatus.Unchanged : DiffStatus.Modified
        });

        var oldRole = NormalizeValue(oldParty?.Attribute("roleLabel")?.Value);
        var newRole = NormalizeValue(newParty?.Attribute("roleLabel")?.Value);
        if (oldRole != null || newRole != null)
        {
            var roleStatus = oldRole == null && newRole != null ? DiffStatus.Added
                : oldRole != null && newRole == null ? DiffStatus.Removed
                : !string.Equals(oldRole, newRole, StringComparison.Ordinal) ? DiffStatus.Modified
                : DiffStatus.Unchanged;

            diffs.Add(new FieldDiffItem
            {
                Section = sectionName,
                FieldName = "RoleLabel",
                FieldLabel = "Vai trò hợp đồng",
                OldValue = oldRole,
                NewValue = newRole,
                Status = roleStatus
            });
        }

        diffs.AddRange(CompareElementFields(sectionName, oldParty, newParty, PartyFields));
        return diffs;
    }

    private static List<FieldDiffItem> CompareElementFields(
        string sectionName,
        XElement? oldParent,
        XElement? newParent,
        (string FieldName, string Label)[] fields)
    {
        var diffs = new List<FieldDiffItem>();

        foreach (var (fieldName, label) in fields)
        {
            var oldVal = NormalizeValue(oldParent?.Element(ContractNs + fieldName)?.Value);
            var newVal = NormalizeValue(newParent?.Element(ContractNs + fieldName)?.Value);

            DiffStatus status;
            if (oldVal == null && newVal == null)
            {
                status = DiffStatus.Unchanged;
            }
            else if (oldVal == null && newVal != null)
            {
                status = DiffStatus.Added;
            }
            else if (oldVal != null && newVal == null)
            {
                status = DiffStatus.Removed;
            }
            else if (!string.Equals(oldVal, newVal, StringComparison.Ordinal))
            {
                status = DiffStatus.Modified;
            }
            else
            {
                status = DiffStatus.Unchanged;
            }

            diffs.Add(new FieldDiffItem
            {
                Section = sectionName,
                FieldName = fieldName,
                FieldLabel = label,
                OldValue = oldVal,
                NewValue = newVal,
                Status = status
            });
        }

        return diffs;
    }

    private static List<ClauseDiffItem> CompareClauses(XElement? oldClausesEl, XElement? newClausesEl)
    {
        var oldClauses = ExtractClauses(oldClausesEl);
        var newClauses = ExtractClauses(newClausesEl);

        var newMap = new Dictionary<string, ParsedClause>(StringComparer.OrdinalIgnoreCase);
        foreach (var clause in newClauses)
        {
            newMap[clause.Key] = clause;
        }

        var diffs = new List<ClauseDiffItem>();
        var matchedNewKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Duyệt điều khoản ở phiên bản cũ để phát hiện Removed, Modified, Unchanged
        foreach (var oldClause in oldClauses)
        {
            if (newMap.TryGetValue(oldClause.Key, out var matchingNew))
            {
                matchedNewKeys.Add(matchingNew.Key);

                var isModified = !string.Equals(oldClause.Title, matchingNew.Title, StringComparison.Ordinal)
                                 || !string.Equals(oldClause.Content, matchingNew.Content, StringComparison.Ordinal);

                diffs.Add(new ClauseDiffItem
                {
                    ClauseId = matchingNew.Key,
                    OldOrder = oldClause.Order,
                    NewOrder = matchingNew.Order,
                    OldTitle = oldClause.Title,
                    NewTitle = matchingNew.Title,
                    OldContent = oldClause.Content,
                    NewContent = matchingNew.Content,
                    Status = isModified ? DiffStatus.Modified : DiffStatus.Unchanged
                });
            }
            else
            {
                diffs.Add(new ClauseDiffItem
                {
                    ClauseId = oldClause.Key,
                    OldOrder = oldClause.Order,
                    NewOrder = null,
                    OldTitle = oldClause.Title,
                    NewTitle = null,
                    OldContent = oldClause.Content,
                    NewContent = null,
                    Status = DiffStatus.Removed
                });
            }
        }

        // Các điều khoản chỉ có ở phiên bản mới -> Added
        foreach (var newClause in newClauses)
        {
            if (!matchedNewKeys.Contains(newClause.Key))
            {
                diffs.Add(new ClauseDiffItem
                {
                    ClauseId = newClause.Key,
                    OldOrder = null,
                    NewOrder = newClause.Order,
                    OldTitle = null,
                    NewTitle = newClause.Title,
                    OldContent = null,
                    NewContent = newClause.Content,
                    Status = DiffStatus.Added
                });
            }
        }

        return diffs
            .OrderBy(d => d.NewOrder ?? d.OldOrder ?? int.MaxValue)
            .ThenBy(d => d.ClauseId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<ParsedClause> ExtractClauses(XElement? clausesEl)
    {
        var list = new List<ParsedClause>();
        if (clausesEl == null)
        {
            return list;
        }

        int fallbackOrder = 1;
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var clauseEl in clausesEl.Elements(ContractNs + "Clause"))
        {
            var order = ParseInt(clauseEl.Attribute("order")?.Value, fallbackOrder);
            var rawId = clauseEl.Attribute("id")?.Value?.Trim();
            var key = !string.IsNullOrWhiteSpace(rawId) ? rawId : $"order-{order}";

            // Bảo đảm key duy nhất ngay cả khi XML ngoài có id trùng
            if (!seenKeys.Add(key))
            {
                key = $"{key}-{order}";
                seenKeys.Add(key);
            }

            list.Add(new ParsedClause(
                Key: key,
                Order: order,
                Title: clauseEl.Element(ContractNs + "Title")?.Value?.Trim() ?? string.Empty,
                Content: clauseEl.Element(ContractNs + "Content")?.Value?.Trim() ?? string.Empty));

            fallbackOrder++;
        }

        return list;
    }

    private string ResolveFullPath(string relativeOrFullPath)
    {
        if (Path.IsPathRooted(relativeOrFullPath))
        {
            return relativeOrFullPath;
        }

        var normalized = relativeOrFullPath.Replace('/', Path.DirectorySeparatorChar);
        return Path.Combine(_env.ContentRootPath, normalized);
    }

    private static string? NormalizeValue(string? raw)
    {
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static int ParseInt(string? value, int fallback)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num)
            ? num
            : fallback;
    }

    private sealed record ParsedClause(string Key, int Order, string Title, string Content);
}
