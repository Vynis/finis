import { Component, EventEmitter, Input, OnDestroy, OnInit, Output } from '@angular/core';
import { Subscription } from 'rxjs';
import { FinisApiService } from '../../services/finis-api.service';
import { Account, AccountTransferRequest, Category, CreditCard, PaymentMethod, Transaction, TransactionCreateUpdate, TransactionStatus, TransactionType } from '../../models/models';

@Component({
  selector: 'app-transaction-modal',
  templateUrl: './transaction-modal.component.html',
  styleUrls: ['./transaction-modal.component.css']
})
export class TransactionModalComponent implements OnInit, OnDestroy {
  @Input() isOpen = false;
  @Input() transactionToEdit: Transaction | null = null;
  @Input() initialDate: string | null = null;

  @Output() close = new EventEmitter<void>();
  @Output() saved = new EventEmitter<void>();

  categories: Category[] = [];
  filteredCategories: Category[] = [];
  otherCategories: Category[] = [];
  creditCards: CreditCard[] = [];
  accounts: Account[] = [];

  // Form Model
  type: TransactionType = TransactionType.Diario;
  isTransferMode: boolean = false;
  date: string = new Date().toISOString().substring(0, 10);
  amount: number | null = null;
  description: string = '';
  categoryId: number | null = null;
  accountId: number | null = null;
  sourceAccountId: number | null = null;
  destinationAccountId: number | null = null;
  paymentMethod: PaymentMethod = PaymentMethod.Pix;
  status: TransactionStatus = TransactionStatus.Realizado;
  notes: string = '';

  // Credit Card fields
  creditCardId: number | null = null;
  installments: number = 1;

  // Recurring / Fixed monthly options
  isRecurring: boolean = false;
  recurrenceMonths: number = 12;
  numberInstallments: boolean = true;
  amountMode: 'per_installment' | 'total' = 'per_installment';

  loading = false;
  errorMessage = '';

  private refreshSub?: Subscription;

  // Enums for template
  TransactionType = TransactionType;
  TransactionStatus = TransactionStatus;
  PaymentMethod = PaymentMethod;

  constructor(private api: FinisApiService) {}

  ngOnInit(): void {
    this.loadCategories();
    this.loadCreditCards();
    this.loadAccounts();

    // Auto-refresh categories, cards and accounts whenever any changes occur in the system
    this.refreshSub = this.api.refresh$.subscribe(() => {
      this.loadCategories();
      this.loadCreditCards();
      this.loadAccounts();
    });
  }

  loadAccounts(): void {
    this.api.getAccounts().subscribe({
      next: accs => {
        this.accounts = accs;
        if (!this.accountId && accs.length > 0) {
          const activeContextId = this.api.getSelectedAccountId();
          this.accountId = (activeContextId && accs.some(a => a.id === activeContextId))
            ? activeContextId
            : accs[0].id;
        }
        this.ensureDefaultTransferAccounts();
      }
    });
  }

  private ensureDefaultTransferAccounts(): void {
    if (this.accounts.length < 2) return;
    const activeContextId = this.api.getSelectedAccountId();
    if (!this.sourceAccountId || !this.accounts.some(a => a.id === this.sourceAccountId)) {
      this.sourceAccountId = (activeContextId && this.accounts.some(a => a.id === activeContextId))
        ? activeContextId
        : this.accounts[0].id;
    }
    if (!this.destinationAccountId || this.destinationAccountId === this.sourceAccountId || !this.accounts.some(a => a.id === this.destinationAccountId)) {
      this.destinationAccountId = this.accounts.find(a => a.id !== this.sourceAccountId)?.id ?? null;
    }
  }

  ngOnDestroy(): void {
    this.refreshSub?.unsubscribe();
  }

  loadCategories(): void {
    this.api.getCategories().subscribe({
      next: cats => {
        this.categories = cats;
        this.filterCategories();
      }
    });
  }

  loadCreditCards(): void {
    this.api.getCreditCards().subscribe({
      next: cards => {
        this.creditCards = cards;
        if (!this.creditCardId && cards.length > 0) {
          this.creditCardId = cards[0].id;
        }
      }
    });
  }

  // Open / Reset form
  resetForm(presetDate?: string, editData?: Transaction | null, options?: { isTransfer?: boolean; sourceAccountId?: number | null }): void {
    this.errorMessage = '';
    this.loading = false;
    this.loadCategories();
    this.loadCreditCards();
    this.loadAccounts();

    if (editData) {
      this.isTransferMode = !!(editData.isTransfer || editData.transferGroupId);
      this.type = editData.type;
      this.date = editData.date.substring(0, 10);
      this.amount = editData.amount;
      this.description = editData.description;
      this.categoryId = editData.categoryId || null;
      this.accountId = editData.accountId || (this.accounts.length > 0 ? this.accounts[0].id : null);
      this.paymentMethod = editData.paymentMethod;
      this.status = editData.status;
      this.notes = editData.notes || '';
      this.creditCardId = editData.creditCardId || (this.creditCards.length > 0 ? this.creditCards[0].id : null);
      this.installments = editData.totalInstallments || 1;
      this.isRecurring = false;
      this.recurrenceMonths = 12;
      this.numberInstallments = true;
      this.amountMode = 'per_installment';

      if (this.isTransferMode) {
        if (editData.type === TransactionType.Entrada) {
          this.destinationAccountId = editData.accountId || null;
          this.sourceAccountId = editData.transferCounterpartAccountId || null;
        } else {
          this.sourceAccountId = editData.accountId || null;
          this.destinationAccountId = editData.transferCounterpartAccountId || null;
        }
        this.ensureDefaultTransferAccounts();
      }
    } else {
      const activeContextId = this.api.getSelectedAccountId();
      this.isTransferMode = !!options?.isTransfer;
      this.type = TransactionType.Diario;
      this.date = presetDate ? presetDate.substring(0, 10) : new Date().toISOString().substring(0, 10);
      this.amount = null;
      this.description = '';
      this.categoryId = null;
      this.accountId = (activeContextId && this.accounts.some(a => a.id === activeContextId))
        ? activeContextId
        : (this.accounts.length > 0 ? this.accounts[0].id : null);
      this.paymentMethod = this.isTransferMode ? PaymentMethod.Transferencia : PaymentMethod.Pix;
      this.status = TransactionStatus.Realizado;
      this.notes = '';
      this.creditCardId = this.creditCards.length > 0 ? this.creditCards[0].id : null;
      this.installments = 1;
      this.isRecurring = false;
      this.recurrenceMonths = 12;
      this.numberInstallments = true;
      this.amountMode = 'per_installment';

      if (options?.sourceAccountId && this.accounts.some(a => a.id === options.sourceAccountId)) {
        this.sourceAccountId = options.sourceAccountId;
      } else {
        this.sourceAccountId = this.accountId;
      }
      this.destinationAccountId = this.accounts.find(a => a.id !== this.sourceAccountId)?.id ?? null;
    }

    this.filterCategories();
  }

  onTypeChange(newType: TransactionType): void {
    if (this.transactionToEdit && (this.transactionToEdit.isTransfer || this.transactionToEdit.transferGroupId)) {
      return;
    }
    this.isTransferMode = false;
    this.type = newType;
    this.filterCategories();
  }

  selectTransferMode(): void {
    if (this.accounts.length < 2) return;
    if (this.transactionToEdit && !(this.transactionToEdit.isTransfer || this.transactionToEdit.transferGroupId)) {
      return;
    }
    this.isTransferMode = true;
    this.errorMessage = '';
    if (Number(this.paymentMethod) === PaymentMethod.CartaoCredito ||
        Number(this.paymentMethod) === PaymentMethod.CartaoDebito ||
        Number(this.paymentMethod) === PaymentMethod.Boleto) {
      this.paymentMethod = PaymentMethod.Transferencia;
    }
    this.ensureDefaultTransferAccounts();
  }

  swapTransferAccounts(): void {
    const tmp = this.sourceAccountId;
    this.sourceAccountId = this.destinationAccountId;
    this.destinationAccountId = tmp;
  }

  onTransferAccountChange(changed: 'source' | 'dest'): void {
    if (this.sourceAccountId && this.destinationAccountId && this.sourceAccountId === this.destinationAccountId) {
      if (changed === 'source') {
        this.destinationAccountId = this.accounts.find(a => a.id !== this.sourceAccountId)?.id ?? null;
      } else {
        this.sourceAccountId = this.accounts.find(a => a.id !== this.destinationAccountId)?.id ?? null;
      }
    }
  }

  filterCategories(): void {
    const curType = Number(this.type);
    this.filteredCategories = this.categories.filter(c => Number(c.type) === curType);
    this.otherCategories = [];

    if (this.categoryId && !this.filteredCategories.some(c => c.id === this.categoryId)) {
      this.categoryId = null;
    }
  }

  onCategoryChange(): void {
    if (this.categoryId) {
      const selected = this.categories.find(c => c.id === this.categoryId);
      if (selected && Number(selected.type) !== Number(this.type)) {
        // Automatically align transaction type with the category
        this.type = selected.type;
        this.filterCategories();
      }
    }
  }

  getTypeName(t: TransactionType | number): string {
    switch (Number(t)) {
      case TransactionType.Entrada: return 'Entrada';
      case TransactionType.SaidaFixa: return 'Saída Fixa';
      case TransactionType.Diario: return 'Gasto Diário';
      default: return 'Geral';
    }
  }

  getSelectedCard(): CreditCard | undefined {
    return this.creditCards.find(c => c.id === this.creditCardId);
  }

  getInstallmentPreview(): string {
    if (!this.amount || this.installments <= 1) return '';
    const perInst = (this.amount / this.installments).toFixed(2);
    return `${this.installments}x de R$ ${perInst}`;
  }

  getRecurrencePerInstallment(): number {
    if (!this.amount) return 0;
    if (this.amountMode === 'total' && this.recurrenceMonths > 1) {
      return Number((this.amount / this.recurrenceMonths).toFixed(2));
    }
    return this.amount;
  }

  getRecurrenceTotal(): number {
    if (!this.amount) return 0;
    if (this.amountMode === 'total') {
      return this.amount;
    }
    return Number((this.amount * this.recurrenceMonths).toFixed(2));
  }

  getRecurrenceDay(): number {
    if (!this.date) return 2;
    return parseInt(this.date.split('-')[2], 10);
  }

  onSubmit(): void {
    if (this.loading) return;

    if (this.isTransferMode) {
      if (!this.amount || this.amount <= 0 || !this.date) {
        this.errorMessage = 'Por favor, informe um valor válido e a data da transferência.';
        return;
      }

      if (!this.sourceAccountId || !this.destinationAccountId) {
        this.errorMessage = 'Por favor, selecione a conta de origem e a conta de destino.';
        return;
      }

      if (this.sourceAccountId === this.destinationAccountId) {
        this.errorMessage = 'A conta de origem e a conta de destino devem ser diferentes.';
        return;
      }

      this.loading = true;
      this.errorMessage = '';

      const transferPayload: AccountTransferRequest = {
        sourceAccountId: Number(this.sourceAccountId),
        destinationAccountId: Number(this.destinationAccountId),
        amount: Number(this.amount),
        date: new Date(this.date + 'T12:00:00Z').toISOString(),
        description: this.description ? this.description.trim() : undefined,
        paymentMethod: Number(this.paymentMethod),
        status: Number(this.status),
        notes: this.notes ? this.notes.trim() : undefined
      };

      const req$ = this.transactionToEdit?.transferGroupId
        ? this.api.updateTransfer(this.transactionToEdit.transferGroupId, transferPayload)
        : this.api.createTransfer(transferPayload);

      req$.subscribe({
        next: () => {
          this.loading = false;
          this.saved.emit();
          this.closeModal();
        },
        error: err => {
          this.loading = false;
          this.errorMessage = err.error?.message || 'Erro ao salvar transferência.';
        }
      });
      return;
    }

    if (!this.description || !this.amount || this.amount <= 0 || !this.date) {
      this.errorMessage = 'Por favor, informe uma descrição, valor válido e data.';
      return;
    }

    if (this.paymentMethod === PaymentMethod.CartaoCredito && this.creditCards.length > 0 && !this.creditCardId) {
      this.errorMessage = 'Por favor, selecione qual cartão de crédito foi utilizado.';
      return;
    }

    this.loading = true;
    this.errorMessage = '';

    const isCard = Number(this.paymentMethod) === PaymentMethod.CartaoCredito;

    const effectiveAmount = (!isCard && this.isRecurring && this.amountMode === 'total' && this.recurrenceMonths > 1)
      ? Number((Number(this.amount) / Number(this.recurrenceMonths)).toFixed(2))
      : Number(this.amount);

    const payload: TransactionCreateUpdate = {
      type: this.type,
      date: new Date(this.date + 'T12:00:00Z').toISOString(),
      amount: effectiveAmount,
      description: this.description.trim(),
      categoryId: this.categoryId ? Number(this.categoryId) : undefined,
      accountId: this.accountId ? Number(this.accountId) : undefined,
      paymentMethod: Number(this.paymentMethod),
      status: Number(this.status),
      notes: this.notes ? this.notes.trim() : undefined,
      creditCardId: (isCard && this.creditCardId) ? Number(this.creditCardId) : undefined,
      installments: isCard ? Math.max(1, Number(this.installments) || 1) : undefined,
      isRecurring: (!isCard && !this.transactionToEdit && this.isRecurring) ? true : undefined,
      recurrenceMonths: (!isCard && !this.transactionToEdit && this.isRecurring) ? Math.max(2, Number(this.recurrenceMonths) || 12) : undefined,
      numberInstallments: (!isCard && !this.transactionToEdit && this.isRecurring) ? this.numberInstallments : undefined
    };

    if (this.transactionToEdit) {
      this.api.updateTransaction(this.transactionToEdit.id, payload).subscribe({
        next: () => {
          this.loading = false;
          this.saved.emit();
          this.closeModal();
        },
        error: err => {
          this.loading = false;
          this.errorMessage = err.error?.message || 'Erro ao atualizar lançamento.';
        }
      });
    } else {
      this.api.createTransaction(payload).subscribe({
        next: () => {
          this.loading = false;
          this.saved.emit();
          this.closeModal();
        },
        error: err => {
          this.loading = false;
          this.errorMessage = err.error?.message || 'Erro ao salvar lançamento.';
        }
      });
    }
  }

  closeModal(): void {
    this.close.emit();
  }
}
