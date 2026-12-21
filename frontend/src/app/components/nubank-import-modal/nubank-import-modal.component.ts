import { Component, EventEmitter, Input, OnChanges, OnDestroy, OnInit, Output, SimpleChanges } from '@angular/core';
import { Subscription } from 'rxjs';
import { FinisApiService } from '../../services/finis-api.service';
import {
  Account,
  Category,
  CreditCard,
  NubankConsolidateRequest,
  NubankConsolidateRow,
  NubankCsvPreviewResponse,
  NubankCsvRowPreview,
  TransactionType
} from '../../models/models';

@Component({
  selector: 'app-nubank-import-modal',
  templateUrl: './nubank-import-modal.component.html',
  styleUrls: ['./nubank-import-modal.component.css']
})
export class NubankImportModalComponent implements OnInit, OnChanges, OnDestroy {
  @Input() isOpen = false;
  @Input() preselectedCardId: number | null = null;

  @Output() close = new EventEmitter<void>();
  @Output() imported = new EventEmitter<void>();

  // Steps: 'upload' | 'preview' | 'success'
  step: 'upload' | 'preview' | 'success' = 'upload';

  // Available options
  creditCards: CreditCard[] = [];
  categories: Category[] = [];
  accounts: Account[] = [];

  // Form selections for Step 1
  selectedCardId: number | null = null;
  selectedAccountId: number | null = null;
  selectedFile: File | null = null;
  pastedCsvText: string = '';
  inputMode: 'file' | 'text' = 'file';

  // Preview data for Step 2
  previewData: NubankCsvPreviewResponse | null = null;
  previewRows: NubankCsvRowPreview[] = [];

  // Filter & Search states in Step 2
  statusFilter: 'all' | 'new' | 'match' | 'exists' | 'ignored' = 'all';
  searchTerm: string = '';

  // Execution states
  loadingCards = false;
  loadingPreview = false;
  consolidating = false;
  errorMessage = '';
  successMessage = '';

  private refreshSub?: Subscription;

  TransactionType = TransactionType;

  constructor(private api: FinisApiService) {}

  ngOnInit(): void {
    this.loadData();
    this.refreshSub = this.api.refresh$.subscribe(() => {
      this.loadData();
    });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['isOpen'] && this.isOpen) {
      this.resetModal();
      if (this.preselectedCardId) {
        this.selectedCardId = this.preselectedCardId;
      }
    }
  }

  ngOnDestroy(): void {
    this.refreshSub?.unsubscribe();
  }

  loadData(): void {
    this.api.getCreditCards().subscribe({
      next: (cards) => {
        this.creditCards = cards;
        if (!this.selectedCardId && cards.length > 0) {
          // Pre-select Nubank or first active card
          const nubank = cards.find(c => c.name.toLowerCase().includes('nubank') || c.brand.toLowerCase().includes('nubank'));
          this.selectedCardId = nubank ? nubank.id : cards[0].id;
        }
      }
    });

    this.api.getCategories().subscribe({
      next: (cats) => {
        this.categories = cats;
      }
    });

    this.api.getAccounts().subscribe({
      next: (accs) => {
        this.accounts = accs;
      }
    });
  }

  resetModal(): void {
    this.step = 'upload';
    this.selectedFile = null;
    this.pastedCsvText = '';
    this.previewData = null;
    this.previewRows = [];
    this.errorMessage = '';
    this.successMessage = '';
    this.statusFilter = 'all';
    this.searchTerm = '';
    this.loadingPreview = false;
    this.consolidating = false;
  }

  onFileSelected(event: any): void {
    const file = event.target.files?.[0];
    if (file) {
      this.selectedFile = file;
      this.errorMessage = '';
    }
  }

  onFileDropped(event: DragEvent): void {
    event.preventDefault();
    if (event.dataTransfer?.files && event.dataTransfer.files.length > 0) {
      this.selectedFile = event.dataTransfer.files[0];
      this.errorMessage = '';
    }
  }

  onDragOver(event: DragEvent): void {
    event.preventDefault();
  }

  generatePreview(): void {
    if (!this.selectedCardId) {
      this.errorMessage = 'Selecione o cartão de crédito para a importação.';
      return;
    }

    this.errorMessage = '';
    this.loadingPreview = true;

    if (this.inputMode === 'file') {
      if (!this.selectedFile) {
        this.errorMessage = 'Por favor, selecione ou arraste um arquivo CSV da fatura do Nubank.';
        this.loadingPreview = false;
        return;
      }

      this.api.previewNubankCsv(this.selectedCardId, this.selectedFile, this.selectedAccountId || undefined)
        .subscribe({
          next: (res) => {
            this.handlePreviewSuccess(res);
          },
          error: (err) => {
            this.loadingPreview = false;
            this.errorMessage = err.error?.message || 'Erro ao processar o arquivo CSV. Verifique a formatação do arquivo.';
          }
        });
    } else {
      if (!this.pastedCsvText.trim()) {
        this.errorMessage = 'Por favor, cole o conteúdo do CSV no campo de texto.';
        this.loadingPreview = false;
        return;
      }

      this.api.previewNubankCsvText(this.selectedCardId, this.pastedCsvText, this.selectedAccountId || undefined)
        .subscribe({
          next: (res) => {
            this.handlePreviewSuccess(res);
          },
          error: (err) => {
            this.loadingPreview = false;
            this.errorMessage = err.error?.message || 'Erro ao processar o texto CSV. Verifique se o cabeçalho "date,title,amount" está presente.';
          }
        });
    }
  }

  private handlePreviewSuccess(res: NubankCsvPreviewResponse): void {
    this.previewData = res;
    this.previewRows = res.rows.map(r => ({ ...r }));
    this.loadingPreview = false;
    this.step = 'preview';
  }

  // --- Filtering & Calculations ---

  get filteredRows(): NubankCsvRowPreview[] {
    return this.previewRows.filter(row => {
      // Filter by status
      if (this.statusFilter === 'new' && row.reconciliationStatus !== 'New') return false;
      if (this.statusFilter === 'match' && row.reconciliationStatus !== 'MatchPrevisto') return false;
      if (this.statusFilter === 'exists' && row.reconciliationStatus !== 'AlreadyExists') return false;
      if (this.statusFilter === 'ignored' && row.reconciliationStatus !== 'IgnoredSpecial') return false;

      // Filter by search term
      if (this.searchTerm.trim()) {
        const term = this.searchTerm.toLowerCase();
        const matchesTitle = row.title.toLowerCase().includes(term);
        const matchesRaw = row.rawTitle.toLowerCase().includes(term);
        const matchesCategory = row.suggestedCategoryName?.toLowerCase().includes(term);
        const matchesNotes = row.notes?.toLowerCase().includes(term);
        return matchesTitle || matchesRaw || matchesCategory || matchesNotes;
      }

      return true;
    });
  }

  getSelectedRowsCount(): number {
    return this.previewRows.filter(r => r.isSelected).length;
  }

  getSelectedTotalAmount(): number {
    return this.previewRows
      .filter(r => r.isSelected)
      .reduce((sum, r) => sum + r.amount, 0);
  }

  toggleSelectAll(checked: boolean): void {
    const currentList = this.filteredRows;
    for (const row of currentList) {
      row.isSelected = checked;
    }
  }

  isAllFilteredSelected(): boolean {
    const currentList = this.filteredRows;
    if (currentList.length === 0) return false;
    return currentList.every(r => r.isSelected);
  }

  backToUpload(): void {
    this.step = 'upload';
    this.errorMessage = '';
  }

  onActionChange(row: NubankCsvRowPreview): void {
    if (row.action === 'Skip') {
      row.isSelected = false;
    } else {
      row.isSelected = true;
    }
  }

  // --- Consolidation Execution ---

  consolidate(): void {
    if (!this.selectedCardId) return;

    const selectedRows = this.previewRows.filter(r => r.isSelected);
    if (selectedRows.length === 0) {
      this.errorMessage = 'Nenhum lançamento selecionado para consolidação. Marque ao menos um item.';
      return;
    }

    this.errorMessage = '';
    this.consolidating = true;

    const rowsPayload: NubankConsolidateRow[] = this.previewRows.map(r => {
      if (!r.isSelected) {
        return {
          date: r.date,
          description: r.title,
          amount: r.amount,
          categoryId: r.suggestedCategoryId,
          type: r.suggestedType,
          installmentNumber: r.installmentNumber,
          totalInstallments: r.totalInstallments,
          invoiceMonth: r.invoiceMonth,
          invoiceYear: r.invoiceYear,
          action: 'Skip',
          matchedTransactionId: r.matchedTransactionId,
          notes: r.notes
        };
      }

      const action = r.action || (r.reconciliationStatus === 'MatchPrevisto' ? 'UpdatePrevisto' : 'Create');
      return {
        date: r.date,
        description: r.title,
        amount: r.amount,
        categoryId: r.suggestedCategoryId,
        type: r.suggestedType,
        installmentNumber: r.installmentNumber,
        totalInstallments: r.totalInstallments,
        invoiceMonth: r.invoiceMonth,
        invoiceYear: r.invoiceYear,
        action: action,
        matchedTransactionId: r.matchedTransactionId,
        notes: r.notes
      };
    });

    const payload: NubankConsolidateRequest = {
      creditCardId: this.selectedCardId,
      accountId: this.selectedAccountId || undefined,
      rows: rowsPayload
    };

    this.api.consolidateNubankCsv(payload).subscribe({
      next: (res) => {
        this.consolidating = false;
        this.successMessage = res.message;
        this.step = 'success';
        this.imported.emit();
      },
      error: (err) => {
        this.consolidating = false;
        this.errorMessage = err.error?.message || 'Erro ao consolidar os lançamentos no sistema.';
      }
    });
  }

  closeModal(): void {
    this.close.emit();
  }
}
