using Microsoft.EntityFrameworkCore;
using System.Runtime.CompilerServices;
using Retrack.API.DTOs;
using Retrack.API.DTOs.Depot;

namespace Retrack.API.Repositories;

public sealed partial class DepotReportRepository
{
    // Dùng chung nguồn dữ liệu cho tổng hợp và bảng chi tiết, tránh lệch công thức giá vốn.
    private static FormattableString CostRows(Guid depotId, DateTime start, DateTime end) => $"""
            WITH sources AS (
                SELECT s.batch_id, SUM(s.quantity) AS quantity,
                       COUNT(*) FILTER (WHERE (CASE WHEN rc.found THEN COALESCE(rc.cost_amount,s.quantity*rc.unit_cost)
                           ELSE COALESCE(s.cost_amount,s.quantity*s.unit_cost) END) IS NULL) AS missing,
                       SUM(CASE WHEN rc.found THEN COALESCE(rc.cost_amount,s.quantity*rc.unit_cost)
                           ELSE COALESCE(s.cost_amount,s.quantity*s.unit_cost) END) AS cost
                FROM depot_batch_cost_sources s JOIN inventory_batches b ON b.id = s.batch_id
                LEFT JOIN LATERAL (SELECT r.unit_cost,r.cost_amount,TRUE AS found FROM depot_cost_reconciliations r WHERE r.batch_source_id = s.id ORDER BY r.sequence_no DESC LIMIT 1) rc ON TRUE
                WHERE b.depot_id = {depotId} GROUP BY s.batch_id
            ), expenses AS (
                SELECT e.batch_id, SUM(e.amount) AS amount FROM (
                    SELECT batch_id, amount FROM depot_batch_expenses
                    UNION ALL SELECT batch_id, amount FROM external_shipments WHERE status='COMPLETED'
                ) e
                JOIN inventory_batches b ON b.id = e.batch_id WHERE b.depot_id = {depotId} GROUP BY e.batch_id
            ), rows AS (
                SELECT 'FACTORY' AS channel, b.id, COALESCE(b.code, b.id::text) AS label, COALESCE(b.settled_at, q.created_at) AS occurred, b.declared_weight_kg AS quantity, 'kg'::text AS unit, b.id AS batch_id, NULL::uuid AS receipt_id,
                    CASE WHEN b.settled_at IS NOT NULL THEN b.gross_amount ELSE q.gross_amount END AS gross,
                    CASE WHEN b.settled_at IS NOT NULL THEN b.net_amount ELSE q.net_amount END AS settlement,
                    CASE WHEN b.settled_at IS NOT NULL THEN COALESCE(b.vat_amount, 0) ELSE COALESCE(q.vat_amount, 0) END AS vat,
                    CASE WHEN s.missing = 0 AND s.quantity = b.declared_weight_kg THEN ROUND(s.cost, 0) ELSE NULL END AS cost,
                    COALESCE(e.amount, 0) AS selling,
                    EXISTS(SELECT 1 FROM depot_batch_cost_sources cs JOIN depot_stock_cost_adjustments a ON a.line_id = cs.source_id
                           WHERE cs.batch_id = b.id AND cs.source_type = 'RECEIPT' AND a.created_at > b.created_at
                           AND NOT EXISTS(SELECT 1 FROM depot_cost_reconciliations rc WHERE rc.adjustment_id = a.id AND rc.batch_source_id = cs.id))
                    OR (b.shipping_method='EXTERNAL' AND NOT EXISTS(SELECT 1 FROM external_shipments sh WHERE sh.batch_id=b.id AND sh.status='COMPLETED'))
                    OR (b.shipping_method='INTERNAL' AND b.shipping_quote_id IS NOT NULL AND NOT EXISTS(
                        SELECT 1 FROM depot_batch_expenses de WHERE de.batch_id=b.id AND de.id=md5('internal-shipping:'||b.id::text)::uuid)) AS needs_review
                FROM inventory_batches b
                LEFT JOIN sources s ON s.batch_id = b.id LEFT JOIN expenses e ON e.batch_id = b.id
                LEFT JOIN batch_quality_checks q ON q.batch_id = b.id
                WHERE b.depot_id = {depotId}
                    AND ((b.settled_at IS NOT NULL AND (b.status = 'PAID' OR (b.status = 'COMPLETED' AND b.settlement_workflow_version = 0))) OR
                         (b.settlement_workflow_version = 0 AND b.settled_at IS NULL AND b.status NOT IN ('CANCELLED', 'REJECTED') AND q.is_accepted AND q.payment_proof_url IS NOT NULL))
                    AND COALESCE(b.settled_at, q.created_at) >= {start} AND COALESCE(b.settled_at, q.created_at) < {end}
                UNION ALL
                SELECT 'REUSABLE', x.id, l.name, x.created_at, x.quantity, l.unit, NULL::uuid, r.id, x.quantity * x.unit_price, x.quantity * x.unit_price, 0,
                       CASE WHEN rc.found THEN COALESCE(rc.cost_amount,rc.unit_cost*x.quantity)
                            ELSE COALESCE(x.cost_amount,x.unit_cost*x.quantity) END, x.selling_cost,
                       EXISTS(SELECT 1 FROM depot_stock_cost_adjustments a WHERE a.line_id = x.line_id AND a.created_at > x.created_at
                              AND NOT EXISTS(SELECT 1 FROM depot_cost_reconciliations r WHERE r.adjustment_id = a.id AND r.reuse_sale_id = x.id))
                FROM depot_reuse_sales x JOIN depot_stock_lines l ON l.id = x.line_id
                LEFT JOIN LATERAL (SELECT r.unit_cost,r.cost_amount,TRUE AS found FROM depot_cost_reconciliations r WHERE r.reuse_sale_id = x.id ORDER BY r.sequence_no DESC LIMIT 1) rc ON TRUE
                JOIN depot_stock_receipts r ON r.id = l.receipt_id
                WHERE r.depot_id = {depotId} AND x.created_at >= {start} AND x.created_at < {end}
            )
            """;

    private static FormattableString Append(FormattableString source, string sql) =>
        FormattableStringFactory.Create(source.Format + sql, source.GetArguments());

    public Task<List<CostChannelDto>> CostChannelsAsync(Guid depotId, DateTime start, DateTime end) =>
        db.Database.SqlQuery<CostChannelDto>(Append(CostRows(depotId, start, end), """
            SELECT c.channel AS "Channel", COUNT(r.channel)::int AS "TransactionCount",
                (COUNT(*) FILTER (WHERE r.channel IS NOT NULL AND (r.cost IS NULL OR r.settlement IS NULL OR r.needs_review)))::int AS "IncompleteCount",
                CASE WHEN COUNT(*) FILTER (WHERE r.channel IS NOT NULL AND r.gross IS NULL) > 0 THEN NULL ELSE COALESCE(SUM(r.gross), 0) END AS "GrossRevenue",
                CASE WHEN COUNT(*) FILTER (WHERE r.channel IS NOT NULL AND r.settlement IS NULL) > 0 THEN NULL ELSE COALESCE(SUM(r.settlement - r.vat), 0) END AS "NetRevenue",
                COALESCE(SUM(r.cost), 0) AS "KnownCostOfGoods", COALESCE(SUM(r.selling), 0) AS "SellingCosts",
                CASE WHEN COUNT(*) FILTER (WHERE r.channel IS NOT NULL AND (r.cost IS NULL OR r.settlement IS NULL OR r.needs_review)) > 0 THEN NULL
                     ELSE COALESCE(SUM(r.settlement - r.vat - r.cost - r.selling), 0) END AS "PretaxDifference",
                COALESCE(SUM(r.vat), 0) AS "OutputVat",
                CASE WHEN COUNT(*) FILTER (WHERE r.channel IS NOT NULL AND r.settlement IS NULL) > 0 THEN NULL ELSE COALESCE(SUM(r.settlement), 0) END AS "SettlementAmount",
                CASE WHEN COUNT(r.channel) > 0 AND COUNT(*) FILTER (WHERE r.cost IS NOT NULL AND r.settlement IS NOT NULL AND NOT r.needs_review) = 0 THEN NULL
                     ELSE COALESCE(SUM(r.settlement - r.vat - r.cost - r.selling)
                         FILTER (WHERE r.cost IS NOT NULL AND r.settlement IS NOT NULL AND NOT r.needs_review), 0) END AS "DeterminedDifference"
            FROM (VALUES ('FACTORY'), ('REUSABLE')) AS c(channel) LEFT JOIN rows r ON r.channel = c.channel
            GROUP BY c.channel ORDER BY c.channel
            """)).ToListAsync();

    public async Task<PagedResult<CostTransactionDto>> CostTransactionsAsync(Guid depotId, DateTime start, DateTime end, DepotQuery query)
    {
        var source = Append(CostRows(depotId, start, end), """
            SELECT id AS "Id", channel AS "Channel", label AS "Label", occurred AS "Date",
                quantity AS "Quantity", unit AS "Unit", batch_id AS "BatchId", receipt_id AS "ReceiptId",
                settlement - vat AS "NetRevenue", cost AS "CostOfGoods", selling AS "SellingCosts",
                CASE WHEN cost IS NULL OR settlement IS NULL OR needs_review THEN NULL
                     ELSE settlement - vat - cost - selling END AS "PretaxDifference",
                needs_review AS "NeedsReconciliation"
            FROM rows
            """);
        var rows = db.Database.SqlQuery<CostTransactionDto>(source);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim().ToLower();
            rows = rows.Where(x => x.Label.ToLower().Contains(search));
        }
        if (query.Status == "INCOMPLETE") rows = rows.Where(x => x.PretaxDifference == null);
        if (query.Status == "COMPLETE") rows = rows.Where(x => x.PretaxDifference != null);
        var total = await rows.CountAsync();
        var offset = (long)(query.Page - 1) * query.PageSize;
        var items = offset > int.MaxValue ? [] : await rows.OrderByDescending(x => x.Date).ThenBy(x => x.Id).ThenBy(x => x.Channel)
            .Skip((int)offset).Take(query.PageSize).ToListAsync();
        return new() { Items = items, TotalCount = total, Page = query.Page, PageSize = query.PageSize };
    }
}
