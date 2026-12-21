using System.ComponentModel.DataAnnotations;
using Finis.Api.Entities;
using Microsoft.AspNetCore.Http;

namespace Finis.Api.DTOs;

public class NubankCsvPreviewRequestDto
{
    [Required(ErrorMessage = "O cartão de crédito deve ser informado.")]
    public int CreditCardId { get; set; }

    public int? AccountId { get; set; }

    public string? CsvContent { get; set; }
}

public class NubankCsvPreviewFormDto
{
    public int CreditCardId { get; set; }
    public int? AccountId { get; set; }
    public IFormFile? File { get; set; }
    public string? CsvContent { get; set; }
}

public class NubankCsvRowPreviewDto
{
    public int Index { get; set; }
    public string RawDate { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string RawTitle { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string RawAmount { get; set; } = string.Empty;
    public decimal Amount { get; set; }

    public int? InstallmentNumber { get; set; }
    public int? TotalInstallments { get; set; }

    public int InvoiceMonth { get; set; }
    public int InvoiceYear { get; set; }
    public string InvoicePeriodName { get; set; } = string.Empty;

    public int? SuggestedCategoryId { get; set; }
    public string? SuggestedCategoryName { get; set; }
    public string? SuggestedCategoryColor { get; set; }
    public string? SuggestedCategoryIcon { get; set; }
    public TransactionType SuggestedType { get; set; } = TransactionType.Diario;

    // Status: "New", "MatchPrevisto", "AlreadyExists", "IgnoredSpecial"
    public string ReconciliationStatus { get; set; } = "New";
    public string StatusBadgeLabel { get; set; } = "Novo";
    public string StatusBadgeColor { get; set; } = "success";

    public int? MatchedTransactionId { get; set; }
    public string? MatchedTransactionDescription { get; set; }
    public decimal? MatchedTransactionAmount { get; set; }
    public DateTime? MatchedTransactionDate { get; set; }
    public TransactionStatus? MatchedTransactionStatus { get; set; }

    public bool IsSelected { get; set; } = true;
    public string Action { get; set; } = "Create"; // "Create", "UpdatePrevisto", "UpdateExisting", "Skip"
    public string? MatchReason { get; set; }
    public string? SpecialTag { get; set; }
    public string? Notes { get; set; }
}

public class NubankCsvPreviewResponseDto
{
    public int CreditCardId { get; set; }
    public string CreditCardName { get; set; } = string.Empty;
    public string CreditCardColor { get; set; } = "#8A05BE";
    public int? AccountId { get; set; }
    public string? AccountName { get; set; }

    public int TotalRows { get; set; }
    public int NewCount { get; set; }
    public int MatchPrevistoCount { get; set; }
    public int AlreadyExistsCount { get; set; }
    public int IgnoredSpecialCount { get; set; }

    public decimal TotalInvoiceAmount { get; set; }
    public decimal TotalSelectedAmount { get; set; }

    public List<NubankCsvRowPreviewDto> Rows { get; set; } = new();
}

public class NubankConsolidateRowDto
{
    [Required]
    public DateTime Date { get; set; }

    [Required]
    [StringLength(200)]
    public string Description { get; set; } = string.Empty;

    [Required]
    public decimal Amount { get; set; }

    public int? CategoryId { get; set; }
    public TransactionType Type { get; set; } = TransactionType.Diario;
    public int? InstallmentNumber { get; set; }
    public int? TotalInstallments { get; set; }
    public int? InvoiceMonth { get; set; }
    public int? InvoiceYear { get; set; }

    // "Create", "UpdatePrevisto", "Skip"
    public string Action { get; set; } = "Create";
    public int? MatchedTransactionId { get; set; }
    public string? Notes { get; set; }
}

public class NubankConsolidateRequestDto
{
    [Required(ErrorMessage = "O cartão de crédito deve ser informado.")]
    public int CreditCardId { get; set; }

    public int? AccountId { get; set; }

    [Required]
    [MinLength(1, ErrorMessage = "Ao menos um lançamento deve ser fornecido.")]
    public List<NubankConsolidateRowDto> Rows { get; set; } = new();
}

public class NubankConsolidateResponseDto
{
    public bool Success { get; set; } = true;
    public int CreatedCount { get; set; }
    public int UpdatedCount { get; set; }
    public int SkippedCount { get; set; }
    public int TotalProcessed { get; set; }
    public decimal TotalAmountConsolidated { get; set; }
    public string Message { get; set; } = string.Empty;
}
