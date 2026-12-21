using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Finis.Api.Data;
using Finis.Api.DTOs;
using Finis.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Finis.Api.Services;

public class NubankImportService : INubankImportService
{
    private readonly FinisDbContext _context;
    private readonly ICreditCardService _cardService;
    private static readonly string[] MonthNamesPtBr = {
        "", "Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho",
        "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro"
    };

    public NubankImportService(FinisDbContext context, ICreditCardService cardService)
    {
        _context = context;
        _cardService = cardService;
    }

    public async Task<NubankCsvPreviewResponseDto> GeneratePreviewAsync(int userId, int creditCardId, string csvContent, int? accountId = null)
    {
        var card = await _context.CreditCards
            .Include(c => c.Account)
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == creditCardId && c.UserId == userId && c.IsActive);

        if (card == null)
        {
            throw new ArgumentException("Cartão de crédito não encontrado ou inativo.");
        }

        int targetAccountId = accountId ?? card.AccountId ?? (await _context.Accounts
            .Where(a => a.UserId == userId && a.IsActive)
            .Select(a => a.Id)
            .FirstOrDefaultAsync());

        var account = await _context.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == targetAccountId && a.UserId == userId);

        // Load available categories
        var categories = await _context.Categories
            .AsNoTracking()
            .Where(c => c.IsDefault || c.UserId == userId)
            .ToListAsync();

        // Load past user transactions to enable intelligent auto-categorization based on user history
        var pastTransactions = await _context.Transactions
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.CategoryId != null)
            .OrderByDescending(t => t.Date)
            .Take(300)
            .Select(t => new { t.Description, t.CategoryId, t.Type })
            .ToListAsync();

        // Fetch existing card transactions for reconciliation
        var existingCardTransactions = await _context.Transactions
            .AsNoTracking()
            .Where(t => t.UserId == userId && t.CreditCardId == creditCardId && !t.IsInvoicePayment)
            .ToListAsync();

        var matchedTransactionIds = new HashSet<int>();

        // Parse CSV lines
        var rawLines = SplitCsvLines(csvContent);
        if (rawLines.Count == 0)
        {
            throw new ArgumentException("O arquivo CSV está vazio ou em formato inválido.");
        }

        int startIndex = 0;
        // Check if first line is header (e.g. date,title,amount)
        if (rawLines[0].Contains("date", StringComparison.OrdinalIgnoreCase) &&
            rawLines[0].Contains("title", StringComparison.OrdinalIgnoreCase))
        {
            startIndex = 1;
        }

        // Determine the target invoice period for this Nubank invoice export.
        // A Nubank invoice CSV corresponds to a single invoice cycle (e.g. Fatura de Novembro).
        // The latest purchase date in the CSV defines the invoice cycle being billed.
        DateTime latestDate = DateTime.MinValue;
        for (int i = startIndex; i < rawLines.Count; i++)
        {
            var cols = ParseCsvLine(rawLines[i]);
            if (cols.Count >= 3 && TryParseDate(cols[0], out DateTime d))
            {
                if (d > latestDate) latestDate = d;
            }
        }

        var (defaultInvoiceYear, defaultInvoiceMonth, _) = latestDate > DateTime.MinValue
            ? _cardService.CalculateInvoicePeriod(latestDate, card.ClosingDay, card.DueDay)
            : (DateTime.Today.Year, DateTime.Today.Month, DateTime.Today);

        var previewRows = new List<NubankCsvRowPreviewDto>();
        int rowIndex = 0;

        for (int i = startIndex; i < rawLines.Count; i++)
        {
            var line = rawLines[i].Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var cols = ParseCsvLine(line);
            if (cols.Count < 3) continue;

            string rawDate = cols[0];
            string rawTitle = cols[1];
            string rawAmount = cols[2];

            if (!TryParseDate(rawDate, out DateTime date))
            {
                continue; // Skip malformed date rows
            }

            if (!TryParseNubankAmount(rawAmount, out decimal amount))
            {
                continue; // Skip malformed amount rows
            }

            rowIndex++;

            // Extract installments if present (e.g. "Planet Park - Parcela 1/5")
            var (cleanTitle, instNum, totalInst) = ExtractInstallments(rawTitle);

            // A Nubank invoice CSV contains all items charged in this specific invoice period.
            // Items with older dates (like previous installments) belong to this invoice cycle.
            int invYear = defaultInvoiceYear;
            int invMonth = defaultInvoiceMonth;
            string invPeriodName = $"{MonthNamesPtBr[invMonth]}/{invYear}";

            // Identify special lines
            string? specialTag = DetectSpecialTag(rawTitle, amount);
            bool isSpecialIgnored = specialTag == "Pagamento de Fatura" || specialTag == "Saldo Pendente / Rotativo";

            // Suggest category and type
            var (sugCatId, sugType) = SuggestCategoryAndType(cleanTitle, specialTag, categories, pastTransactions);
            var sugCat = categories.FirstOrDefault(c => c.Id == sugCatId);

            // Reconcile with existing transactions (checking invoice period, values and descriptions)
            var (match, matchReason) = FindMatchingTransaction(existingCardTransactions, matchedTransactionIds, date, amount, cleanTitle, invYear, invMonth);

            string status = "New";
            string badgeLabel = "Novo";
            string badgeColor = "success";
            bool isSelected = true;
            string action = "Create";
            string notes = "Novo lançamento a ser incluído na fatura.";

            int? matchedId = null;
            string? matchedDesc = null;
            decimal? matchedAmount = null;
            DateTime? matchedDate = null;
            TransactionStatus? matchedStatus = null;

            if (isSpecialIgnored)
            {
                status = "IgnoredSpecial";
                badgeLabel = specialTag == "Pagamento de Fatura" ? "Pagamento Fatura" : "Saldo Anterior";
                badgeColor = "secondary";
                isSelected = false;
                action = "Skip";
                notes = specialTag == "Pagamento de Fatura"
                    ? "Pagamento de fatura recebido pelo Nubank. Desmarcado por padrão para não duplicar a quitação no Termômetro."
                    : "Saldo financiado/pendente do mês anterior. Desmarcado por padrão para evitar duplicidade de compras passadas.";
            }
            else if (match != null)
            {
                matchedTransactionIds.Add(match.Id);
                matchedId = match.Id;
                matchedDesc = match.Description;
                matchedAmount = match.Amount;
                matchedDate = match.Date;
                matchedStatus = match.Status;
                notes = matchReason;

                if (match.Status == TransactionStatus.Previsto)
                {
                    status = "MatchPrevisto";
                    badgeLabel = "Conciliar Previsto";
                    badgeColor = "warning";
                    isSelected = true;
                    action = "UpdatePrevisto";
                }
                else
                {
                    status = "AlreadyExists";
                    badgeLabel = "Já na Fatura";
                    badgeColor = "primary";
                    isSelected = false; // Desmarcado por segurança para não duplicar!
                    action = "Skip";
                }
            }
            else if (specialTag == "Estorno / Crédito")
            {
                status = "New";
                badgeLabel = "Estorno / Crédito";
                badgeColor = "info";
                isSelected = true;
                action = "Create";
                notes = "Estorno ou crédito abatido no valor da fatura.";
            }

            previewRows.Add(new NubankCsvRowPreviewDto
            {
                Index = rowIndex,
                RawDate = rawDate,
                Date = date,
                RawTitle = rawTitle,
                Title = cleanTitle,
                RawAmount = rawAmount,
                Amount = amount,
                InstallmentNumber = instNum,
                TotalInstallments = totalInst,
                InvoiceMonth = invMonth,
                InvoiceYear = invYear,
                InvoicePeriodName = invPeriodName,
                SuggestedCategoryId = sugCat?.Id,
                SuggestedCategoryName = sugCat?.Name ?? "Sem categoria",
                SuggestedCategoryColor = sugCat?.ColorHex ?? "#6B7280",
                SuggestedCategoryIcon = sugCat?.Icon ?? "tag",
                SuggestedType = sugType,
                ReconciliationStatus = status,
                StatusBadgeLabel = badgeLabel,
                StatusBadgeColor = badgeColor,
                MatchedTransactionId = matchedId,
                MatchedTransactionDescription = matchedDesc,
                MatchedTransactionAmount = matchedAmount,
                MatchedTransactionDate = matchedDate,
                MatchedTransactionStatus = matchedStatus,
                IsSelected = isSelected,
                Action = action,
                MatchReason = match != null ? matchReason : null,
                SpecialTag = specialTag,
                Notes = notes
            });
        }

        var response = new NubankCsvPreviewResponseDto
        {
            CreditCardId = card.Id,
            CreditCardName = card.Name,
            CreditCardColor = card.ColorHex,
            AccountId = account?.Id,
            AccountName = account?.Name,
            TotalRows = previewRows.Count,
            NewCount = previewRows.Count(r => r.ReconciliationStatus == "New"),
            MatchPrevistoCount = previewRows.Count(r => r.ReconciliationStatus == "MatchPrevisto"),
            AlreadyExistsCount = previewRows.Count(r => r.ReconciliationStatus == "AlreadyExists"),
            IgnoredSpecialCount = previewRows.Count(r => r.ReconciliationStatus == "IgnoredSpecial"),
            TotalInvoiceAmount = previewRows.Where(r => r.SpecialTag != "Pagamento de Fatura" && r.SpecialTag != "Saldo Pendente / Rotativo").Sum(r => r.Amount),
            TotalSelectedAmount = previewRows.Where(r => r.IsSelected).Sum(r => r.Amount),
            Rows = previewRows
        };

        return response;
    }

    public async Task<NubankConsolidateResponseDto> ConsolidateAsync(int userId, NubankConsolidateRequestDto dto)
    {
        var card = await _context.CreditCards
            .FirstOrDefaultAsync(c => c.Id == dto.CreditCardId && c.UserId == userId && c.IsActive);

        if (card == null)
        {
            throw new ArgumentException("Cartão de crédito não encontrado ou inativo.");
        }

        int targetAccountId = dto.AccountId ?? card.AccountId ?? (await _context.Accounts
            .Where(a => a.UserId == userId && a.IsActive)
            .Select(a => a.Id)
            .FirstOrDefaultAsync());

        int createdCount = 0;
        int updatedCount = 0;
        int skippedCount = 0;
        decimal totalConsolidatedAmount = 0;

        var strategy = _context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            using var dbTransaction = await _context.Database.BeginTransactionAsync();

            try
            {
                foreach (var row in dto.Rows)
                {
                    if (row.Action == "Skip")
                    {
                        skippedCount++;
                        continue;
                    }

                    if ((row.Action == "UpdatePrevisto" || row.Action == "UpdateExisting") && row.MatchedTransactionId.HasValue)
                    {
                        var existing = await _context.Transactions
                            .FirstOrDefaultAsync(t => t.Id == row.MatchedTransactionId.Value && t.UserId == userId);

                        if (existing != null)
                        {
                            existing.Status = TransactionStatus.Realizado;
                            existing.Date = row.Date;
                            existing.Amount = row.Amount;
                            existing.Description = row.Description.Trim();
                            existing.PaymentMethod = PaymentMethod.CartaoCredito;
                            existing.CreditCardId = card.Id;

                            if (row.CategoryId.HasValue)
                            {
                                existing.CategoryId = row.CategoryId.Value;
                            }

                            if (row.InstallmentNumber.HasValue)
                            {
                                existing.InstallmentNumber = row.InstallmentNumber.Value;
                                existing.TotalInstallments = row.TotalInstallments;
                            }

                            if (row.InvoiceMonth.HasValue && row.InvoiceYear.HasValue)
                            {
                                existing.InvoiceMonth = row.InvoiceMonth.Value;
                                existing.InvoiceYear = row.InvoiceYear.Value;
                            }

                            string noteTag = row.Action == "UpdatePrevisto" ? "[Consolidado Fatura Nubank]" : "[Atualizado Fatura Nubank]";
                            if (string.IsNullOrWhiteSpace(existing.Notes))
                            {
                                existing.Notes = noteTag;
                            }
                            else if (!existing.Notes.Contains(noteTag))
                            {
                                existing.Notes = $"{existing.Notes} {noteTag}";
                            }

                            updatedCount++;
                            totalConsolidatedAmount += row.Amount;
                            continue;
                        }
                    }

                    // Default action: Create new transaction
                    var (invYear, invMonth, _) = _cardService.CalculateInvoicePeriod(row.Date, card.ClosingDay, card.DueDay);

                    string desc = row.Description.Trim();
                    if (row.InstallmentNumber.HasValue && row.TotalInstallments.HasValue && !desc.Contains("Parcela"))
                    {
                        desc = $"{desc} ({row.InstallmentNumber.Value}/{row.TotalInstallments.Value})";
                    }

                    var resolvedType = (row.Amount < 0 || row.Type == TransactionType.Entrada) ? TransactionType.Entrada : row.Type;
                    decimal positiveAmount = Math.Abs(row.Amount);

                    var newTx = new Transaction
                    {
                        UserId = userId,
                        AccountId = targetAccountId > 0 ? targetAccountId : null,
                        Date = row.Date,
                        Type = resolvedType,
                        Amount = positiveAmount,
                        Description = desc,
                        CategoryId = row.CategoryId,
                        Status = TransactionStatus.Realizado,
                        PaymentMethod = PaymentMethod.CartaoCredito,
                        CreditCardId = card.Id,
                        InstallmentNumber = row.InstallmentNumber,
                        TotalInstallments = row.TotalInstallments,
                        InvoiceMonth = row.InvoiceMonth ?? invMonth,
                        InvoiceYear = row.InvoiceYear ?? invYear,
                        Notes = string.IsNullOrWhiteSpace(row.Notes) ? "[Importado Fatura Nubank]" : $"{row.Notes.Trim()} [Importado Fatura Nubank]",
                        CreatedAt = DateTime.UtcNow
                    };

                    _context.Transactions.Add(newTx);
                    createdCount++;
                    decimal signedAmount = resolvedType == TransactionType.Entrada ? -positiveAmount : positiveAmount;
                    totalConsolidatedAmount += signedAmount;
                }

                await _context.SaveChangesAsync();
                await dbTransaction.CommitAsync();

                return new NubankConsolidateResponseDto
                {
                    Success = true,
                    CreatedCount = createdCount,
                    UpdatedCount = updatedCount,
                    SkippedCount = skippedCount,
                    TotalProcessed = createdCount + updatedCount,
                    TotalAmountConsolidated = totalConsolidatedAmount,
                    Message = $"Consolidação realizada com sucesso! {createdCount} novo(s) lançamento(s) criado(s) e {updatedCount} lançamento(s) atualizado(s)."
                };
            }
            catch
            {
                await dbTransaction.RollbackAsync();
                throw;
            }
        });
    }

    #region Helper Methods

    public static List<string> SplitCsvLines(string csvContent)
    {
        if (string.IsNullOrEmpty(csvContent)) return new List<string>();

        // Remove UTF-8 BOM if present
        if (csvContent.StartsWith("\uFEFF"))
        {
            csvContent = csvContent.Substring(1);
        }

        var lines = new List<string>();
        var reader = new StringReader(csvContent);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                lines.Add(line);
            }
        }
        return lines;
    }

    public static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        if (line == null) return result;

        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++; // skip escaped quote
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        result.Add(sb.ToString().Trim());
        return result;
    }

    public static bool TryParseDate(string raw, out DateTime date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string cleaned = raw.Trim('"', ' ', '\t');
        string[] formats = { "yyyy-MM-dd", "dd/MM/yyyy", "yyyy/MM/dd", "dd-MM-yyyy", "yyyy.MM.dd" };

        if (DateTime.TryParseExact(cleaned, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        return DateTime.TryParse(cleaned, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public static bool TryParseNubankAmount(string raw, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string cleaned = raw.Trim('"', ' ', '\t', '\r', '\n');

        bool isNegative = false;
        if (cleaned.StartsWith("-"))
        {
            isNegative = true;
            cleaned = cleaned.Substring(1).Trim();
        }
        else if (cleaned.StartsWith("+"))
        {
            cleaned = cleaned.Substring(1).Trim();
        }

        // Brazilian standard: "2.711,64" -> dot is thousand separator, comma is decimal separator
        if (cleaned.Contains(','))
        {
            cleaned = cleaned.Replace(".", "").Replace(',', '.');
        }

        if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal val))
        {
            amount = isNegative ? -val : val;
            return true;
        }

        return false;
    }

    public static (string CleanTitle, int? InstallmentNumber, int? TotalInstallments) ExtractInstallments(string rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return (string.Empty, null, null);

        string cleaned = rawTitle.Trim('"', ' ');

        // Match pattern: "... - Parcela 1/5" or "... Parcela 1/5"
        var match = Regex.Match(cleaned, @"^(.*?)(?:\s*-\s*Parcela\s+(\d+)\s*/\s*(\d+))\s*$", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            string cleanTitle = match.Groups[1].Value.Trim();
            if (int.TryParse(match.Groups[2].Value, out int instNum) &&
                int.TryParse(match.Groups[3].Value, out int totalInst))
            {
                return (cleanTitle, instNum, totalInst);
            }
        }

        return (cleaned, null, null);
    }

    public static string? DetectSpecialTag(string rawTitle, decimal amount)
    {
        string t = rawTitle.ToLowerInvariant();

        if (t.Contains("pagamento recebido") || (amount < 0 && t.Contains("pagamento")))
        {
            return "Pagamento de Fatura";
        }

        if (t.Contains("valor pendente") || t.Contains("saldo pendente") || t.Contains("rotativo"))
        {
            return "Saldo Pendente / Rotativo";
        }

        if (t.StartsWith("estorno") || amount < 0)
        {
            return "Estorno / Crédito";
        }

        if (t.Contains("juros") || t.Contains("multa") || t.Contains("iof"))
        {
            return "Encargos / Impostos";
        }

        return null;
    }

    private static (int? CategoryId, TransactionType Type) SuggestCategoryAndType(
        string title,
        string? specialTag,
        List<Category> categories,
        IEnumerable<dynamic> pastTransactions)
    {
        string lower = title.ToLowerInvariant();

        // 1. Try finding in user's past transactions
        foreach (var past in pastTransactions)
        {
            string pastDesc = ((string)past.Description).ToLowerInvariant();
            if (pastDesc.Contains(lower) || lower.Contains(pastDesc))
            {
                return ((int?)past.CategoryId, (TransactionType)past.Type);
            }
        }

        // 2. Keyword heuristic
        if (specialTag == "Estorno / Crédito")
        {
            var estornoCat = categories.FirstOrDefault(c => c.Type == TransactionType.Entrada && (c.Name.Contains("Estorno", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Outras Entradas", StringComparison.OrdinalIgnoreCase)))
                             ?? categories.FirstOrDefault(c => c.Type == TransactionType.Entrada);
            return (estornoCat?.Id, TransactionType.Entrada);
        }

        if (specialTag == "Encargos / Impostos")
        {
            var faturaCat = categories.FirstOrDefault(c => c.Name.Contains("Fatura", StringComparison.OrdinalIgnoreCase));
            if (faturaCat != null) return (faturaCat.Id, TransactionType.SaidaFixa);
        }

        if (Regex.IsMatch(lower, @"\b(ifood|restaurante|rest|lanche|burger|hamburguer|pizza|massa|acai|padaria|cafe|churrascaria)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Restaurante", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Delivery", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(mercado|supermercado|carrefour|assai|atacadao|pao de acucar)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Supermercado", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(combustivel|posto|gasolina|etanol|baratao|shell|ipiranga|uber|99)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Combustível", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Transporte", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(farmacia|drogaria|droga|pague menos|raia|drogasil)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Farmácia", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Saúde", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(pet|petshop|liderpet|agropop|veterin)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Pet", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
            var despesasCat = categories.FirstOrDefault(c => c.Name.Contains("Diversas", StringComparison.OrdinalIgnoreCase));
            if (despesasCat != null) return (despesasCat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(prime|amazonprime|netflix|spotify|moises|disney|hbo|youtube|assinatura)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Assinaturas", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.SaidaFixa);
        }

        if (Regex.IsMatch(lower, @"\b(amazon|mercado livre|shopee|magalu|vestuario|loja|calcados)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Compras", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Vestuário", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(barber|barbearia|ijbarber|salao|cabelo)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Lazer", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Diversas", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        if (Regex.IsMatch(lower, @"\b(oficina|mecanica|bateria|golbaterias|auto)\b"))
        {
            var cat = categories.FirstOrDefault(c => c.Name.Contains("Transporte", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("Diversas", StringComparison.OrdinalIgnoreCase));
            if (cat != null) return (cat.Id, TransactionType.Diario);
        }

        // Default fallback
        var defaultCat = categories.FirstOrDefault(c => c.Name.Contains("Diversas", StringComparison.OrdinalIgnoreCase))
                         ?? categories.FirstOrDefault(c => c.Type == TransactionType.Diario);

        return (defaultCat?.Id, TransactionType.Diario);
    }

    private static (Transaction? Matched, string MatchReason) FindMatchingTransaction(
        List<Transaction> existing,
        HashSet<int> alreadyMatchedIds,
        DateTime date,
        decimal amount,
        string cleanTitle,
        int invYear,
        int invMonth)
    {
        decimal absAmount = Math.Abs(amount);

        // Filter available existing transactions (not already matched to an earlier CSV row)
        var candidates = existing.Where(t => !alreadyMatchedIds.Contains(t.Id)).ToList();

        // 1. Same invoice + Same amount + Same date
        var exactDateInInvoice = candidates.FirstOrDefault(t =>
            t.InvoiceYear == invYear && t.InvoiceMonth == invMonth &&
            Math.Abs(t.Amount) == absAmount &&
            t.Date.Date == date.Date);

        if (exactDateInInvoice != null)
        {
            return (exactDateInInvoice, $"Mesma data ({date:dd/MM}) e valor idêntico (R$ {absAmount:N2}) na fatura #{exactDateInInvoice.Id}");
        }

        // 2. Same invoice + Same amount + Semantic description overlap (e.g. "Hold Oficina", "Planet Park", "Baratão")
        var semanticInInvoice = candidates.FirstOrDefault(t =>
            t.InvoiceYear == invYear && t.InvoiceMonth == invMonth &&
            Math.Abs(t.Amount) == absAmount &&
            DoesDescriptionsOverlap(t.Description, cleanTitle));

        if (semanticInInvoice != null)
        {
            return (semanticInInvoice, $"Mesmo valor e estabelecimento correspondente ('{semanticInInvoice.Description}') nesta fatura (#{semanticInInvoice.Id})");
        }

        // 3. Same invoice + Same amount + Close date (+/- 5 days)
        var closeDateInInvoice = candidates.FirstOrDefault(t =>
            t.InvoiceYear == invYear && t.InvoiceMonth == invMonth &&
            Math.Abs(t.Amount) == absAmount &&
            Math.Abs((t.Date.Date - date.Date).TotalDays) <= 5);

        if (closeDateInInvoice != null)
        {
            return (closeDateInInvoice, $"Mesmo valor com data aproximada ({closeDateInInvoice.Date:dd/MM}) nesta fatura (#{closeDateInInvoice.Id}: '{closeDateInInvoice.Description}')");
        }

        // 4. Same invoice + Same amount (any date within this invoice!)
        var amountInInvoice = candidates.FirstOrDefault(t =>
            t.InvoiceYear == invYear && t.InvoiceMonth == invMonth &&
            Math.Abs(t.Amount) == absAmount);

        if (amountInInvoice != null)
        {
            return (amountInInvoice, $"Valor de R$ {absAmount:N2} já cadastrado nesta fatura (#{amountInInvoice.Id}: '{amountInInvoice.Description}' em {amountInInvoice.Date:dd/MM})");
        }

        // 5. Fallback across invoice boundaries: same amount and matching description within +/- 5 days
        var closeDateAnywhere = candidates.FirstOrDefault(t =>
            Math.Abs(t.Amount) == absAmount &&
            Math.Abs((t.Date.Date - date.Date).TotalDays) <= 5 &&
            DoesDescriptionsOverlap(t.Description, cleanTitle));

        if (closeDateAnywhere != null)
        {
            return (closeDateAnywhere, $"Lançamento com mesmo valor e nome em data próxima (#{closeDateAnywhere.Id}: '{closeDateAnywhere.Description}')");
        }

        return (null, string.Empty);
    }

    private static bool DoesDescriptionsOverlap(string desc1, string desc2)
    {
        if (string.IsNullOrWhiteSpace(desc1) || string.IsNullOrWhiteSpace(desc2)) return false;

        string d1 = RemoveDiacritics(desc1).ToLowerInvariant();
        string d2 = RemoveDiacritics(desc2).ToLowerInvariant();

        // Check if normalized compact form contains the other (e.g. "liderpet" contains "liderpet")
        string compact1 = Regex.Replace(d1, @"[^a-z0-9]", "");
        string compact2 = Regex.Replace(d2, @"[^a-z0-9]", "");

        if (compact1.Length >= 4 && compact2.Length >= 4)
        {
            if (compact1.Contains(compact2) || compact2.Contains(compact1)) return true;
        }

        // Tokenize words
        var stopWords = new HashSet<string> { "de", "do", "da", "dos", "das", "em", "para", "por", "com", "sem", "sob", "sobre", "parcela", "loja", "ltda", "me", "eireli", "sa", "pagamento" };
        var words1 = Regex.Split(d1, @"[^a-z0-9]+")
            .Where(w => w.Length >= 3 && !stopWords.Contains(w))
            .ToHashSet();

        var words2 = Regex.Split(d2, @"[^a-z0-9]+")
            .Where(w => w.Length >= 3 && !stopWords.Contains(w))
            .ToHashSet();

        return words1.Overlaps(words2);
    }

    private static string RemoveDiacritics(string text)
    {
        var normalizedString = text.Normalize(NormalizationForm.FormD);
        var stringBuilder = new StringBuilder();

        foreach (var c in normalizedString)
        {
            var unicodeCategory = CharUnicodeInfo.GetUnicodeCategory(c);
            if (unicodeCategory != UnicodeCategory.NonSpacingMark)
            {
                stringBuilder.Append(c);
            }
        }

        return stringBuilder.ToString().Normalize(NormalizationForm.FormC);
    }

    #endregion
}
