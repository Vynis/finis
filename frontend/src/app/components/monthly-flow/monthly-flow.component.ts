import { Component, EventEmitter, OnDestroy, OnInit, Output } from '@angular/core';
import { Subscription } from 'rxjs';
import { FinisApiService } from '../../services/finis-api.service';
import { DailyFlow, MonthlyFlowResponse, Transaction } from '../../models/models';

@Component({
  selector: 'app-monthly-flow',
  templateUrl: './monthly-flow.component.html',
  styleUrls: ['./monthly-flow.component.css']
})
export class MonthlyFlowComponent implements OnInit, OnDestroy {
  flow: MonthlyFlowResponse | null = null;
  loading = false;
  selectedYear: number = new Date().getFullYear();
  selectedMonth: number = new Date().getMonth() + 1;
  private refreshSub?: Subscription;

  // View switcher & General List filters
  viewMode: 'daily' | 'list' = 'daily';
  searchTerm = '';
  typeFilter: 'all' | 'income' | 'fixed' | 'daily' | 'transfer' = 'all';
  statusFilter: 'all' | 'realized' | 'pending' | 'overdue' = 'all';
  paymentMethodFilter: number | 'all' = 'all';
  categoryFilter = 'all';
  sortField: 'date' | 'amount' | 'description' | 'type' = 'date';
  sortDirection: 'asc' | 'desc' = 'desc';

  availableYears: number[] = [2024, 2025, 2026, 2027];
  months = [
    { value: 1, name: 'Janeiro' },
    { value: 2, name: 'Fevereiro' },
    { value: 3, name: 'Março' },
    { value: 4, name: 'Abril' },
    { value: 5, name: 'Maio' },
    { value: 6, name: 'Junho' },
    { value: 7, name: 'Julho' },
    { value: 8, name: 'Agosto' },
    { value: 9, name: 'Setembro' },
    { value: 10, name: 'Outubro' },
    { value: 11, name: 'Novembro' },
    { value: 12, name: 'Dezembro' }
  ];

  @Output() openNewTransaction = new EventEmitter<{ day?: number; date?: string }>();
  @Output() editTransaction = new EventEmitter<Transaction>();

  constructor(private api: FinisApiService) {}

  ngOnInit(): void {
    const savedView = localStorage.getItem('finis_monthly_flow_view');
    if (savedView === 'daily' || savedView === 'list') {
      this.viewMode = savedView;
    }
    this.loadMonthlyFlow();
    this.refreshSub = this.api.refresh$.subscribe(() => {
      this.loadMonthlyFlow();
    });
  }

  setViewMode(mode: 'daily' | 'list'): void {
    this.viewMode = mode;
    localStorage.setItem('finis_monthly_flow_view', mode);
  }

  ngOnDestroy(): void {
    this.refreshSub?.unsubscribe();
  }

  loadMonthlyFlow(): void {
    this.loading = true;
    this.api.getMonthlyFlow(this.selectedYear, this.selectedMonth).subscribe({
      next: data => {
        if (data && data.days) {
          let runningReal = data.initialBalance || 0;
          let todayReal = runningReal;
          const today = new Date();
          const isCurrentMonth = today.getFullYear() === data.year && (today.getMonth() + 1) === data.month;

          const isConsolidated = this.api.getSelectedAccountId() === null;
          data.days.forEach(d => {
            if (d.realBalance === undefined || d.realBalance === null) {
              const dayRealIncome = (d.transactions || [])
                .filter(t => t.type === 1 && t.status === 1 && (!isConsolidated || !(t.isTransfer || t.transferGroupId)))
                .reduce((sum, t) => sum + (Number(t.amount) || 0), 0);
              const dayRealExpenses = (d.transactions || [])
                .filter(t => (t.type === 2 || t.type === 3) && t.status === 1 && (t.paymentMethod !== 2 || t.isInvoicePayment) && (!isConsolidated || !(t.isTransfer || t.transferGroupId)))
                .reduce((sum, t) => sum + (Number(t.amount) || 0), 0);
              runningReal = runningReal + dayRealIncome - dayRealExpenses;
              d.realBalance = runningReal;
            } else {
              runningReal = d.realBalance;
            }
            const dDate = new Date(d.date);
            if (isCurrentMonth && dDate.getDate() === today.getDate()) {
              todayReal = d.realBalance;
            }
          });
          if (data.realBankBalance === undefined || data.realBankBalance === null) {
            data.realBankBalance = isCurrentMonth ? todayReal : runningReal;
          }
        }
        this.flow = data;
        this.loading = false;
      },
      error: () => {
        this.loading = false;
      }
    });
  }

  changeMonth(delta: number): void {
    let newMonth = this.selectedMonth + delta;
    if (newMonth < 1) {
      newMonth = 12;
      this.selectedYear--;
    } else if (newMonth > 12) {
      newMonth = 1;
      this.selectedYear++;
    }
    this.selectedMonth = newMonth;
    this.loadMonthlyFlow();
  }

  onMonthSelect(m: number): void {
    this.selectedMonth = m;
    this.loadMonthlyFlow();
  }

  onYearSelect(y: number): void {
    this.selectedYear = y;
    this.loadMonthlyFlow();
  }

  toggleDay(day: DailyFlow): void {
    day.expanded = !day.expanded;
  }

  onAddForDay(day: DailyFlow, event: MouseEvent): void {
    event.stopPropagation();
    this.openNewTransaction.emit({ day: day.day, date: day.date });
  }

  onEdit(t: Transaction, event: MouseEvent): void {
    event.stopPropagation();
    this.editTransaction.emit(t);
  }

  onToggleStatus(t: Transaction, event: MouseEvent): void {
    event.stopPropagation();
    if (t.id <= 0) return;
    this.api.toggleTransactionStatus(t.id).subscribe();
  }

  onDelete(t: Transaction, event: MouseEvent): void {
    event.stopPropagation();
    if (t.isTransfer || t.transferGroupId) {
      if (confirm(`"${t.description}" é uma transferência entre contas.\n\nExcluir este lançamento também removerá o lançamento correspondente na outra conta. Deseja continuar?`)) {
        this.api.deleteTransaction(t.id).subscribe();
      }
    } else if (t.recurrenceGroupId || t.isRecurring) {
      const ans = confirm(`"${t.description}" faz parte de uma série recorrente.\n\nDeseja excluir também as repetições futuras deste lançamento?\n\n• Clique [OK] para excluir este e os futuros.\n• Clique [Cancelar] se deseja excluir apenas este mês.`);
      if (ans) {
        this.api.deleteTransaction(t.id, { deleteFuture: true }).subscribe();
      } else {
        if (confirm(`Deseja excluir APENAS o lançamento deste mês ("${t.description}")?`)) {
          this.api.deleteTransaction(t.id).subscribe();
        }
      }
    } else {
      if (confirm(`Deseja realmente excluir o lançamento "${t.description}" de R$ ${t.amount.toFixed(2)}?`)) {
        this.api.deleteTransaction(t.id).subscribe();
      }
    }
  }

  isWeekend(dayOfWeek: string): boolean {
    return dayOfWeek === 'Sábado' || dayOfWeek === 'Domingo';
  }

  isToday(dateStr: string): boolean {
    const today = new Date();
    const d = new Date(dateStr);
    return today.getFullYear() === d.getFullYear() &&
           today.getMonth() === d.getMonth() &&
           today.getDate() === d.getDate();
  }

  isOverdue(dateStr: string, status: number): boolean {
    if (status !== 2) return false;
    const today = new Date();
    today.setHours(0, 0, 0, 0);
    const d = new Date(dateStr);
    d.setHours(0, 0, 0, 0);
    return d.getTime() < today.getTime();
  }

  onAddTransaction(): void {
    this.openNewTransaction.emit({});
  }

  getAllMonthTransactions(): Transaction[] {
    if (!this.flow?.days) return [];
    return this.flow.days.flatMap(d => d.transactions || []);
  }

  getAvailableCategories(): string[] {
    const names = new Set<string>();
    for (const t of this.getAllMonthTransactions()) {
      if (t.isTransfer || t.transferGroupId) continue;
      if (t.categoryName) names.add(t.categoryName);
    }
    return Array.from(names).sort((a, b) => a.localeCompare(b, 'pt-BR'));
  }

  hasActiveFilters(): boolean {
    return !!(
      this.searchTerm.trim() ||
      this.typeFilter !== 'all' ||
      this.statusFilter !== 'all' ||
      this.paymentMethodFilter !== 'all' ||
      this.categoryFilter !== 'all'
    );
  }

  clearFilters(): void {
    this.searchTerm = '';
    this.typeFilter = 'all';
    this.statusFilter = 'all';
    this.paymentMethodFilter = 'all';
    this.categoryFilter = 'all';
  }

  toggleSort(field: 'date' | 'amount' | 'description' | 'type'): void {
    if (this.sortField === field) {
      this.sortDirection = this.sortDirection === 'asc' ? 'desc' : 'asc';
    } else {
      this.sortField = field;
      this.sortDirection = field === 'date' || field === 'amount' ? 'desc' : 'asc';
    }
  }

  getFilteredTransactions(): Transaction[] {
    const term = this.searchTerm.trim().toLowerCase();
    const filtered = this.getAllMonthTransactions().filter(t => {
      const isTransfer = !!(t.isTransfer || t.transferGroupId);

      if (this.typeFilter === 'transfer' && !isTransfer) return false;
      if (this.typeFilter === 'income' && (isTransfer || t.type !== 1)) return false;
      if (this.typeFilter === 'fixed' && (isTransfer || t.type !== 2)) return false;
      if (this.typeFilter === 'daily' && (isTransfer || t.type !== 3)) return false;

      if (this.statusFilter === 'realized' && t.status !== 1) return false;
      if (this.statusFilter === 'pending' && (t.status !== 2 || this.isOverdue(t.date, t.status))) return false;
      if (this.statusFilter === 'overdue' && !this.isOverdue(t.date, t.status)) return false;

      if (this.paymentMethodFilter !== 'all' && Number(t.paymentMethod) !== Number(this.paymentMethodFilter)) {
        return false;
      }

      if (this.categoryFilter !== 'all') {
        if (this.categoryFilter === '__transfer__') {
          if (!isTransfer) return false;
        } else if (isTransfer || t.categoryName !== this.categoryFilter) {
          return false;
        }
      }

      if (term) {
        const haystack = [
          t.description,
          t.notes,
          t.categoryName,
          t.accountName,
          t.transferCounterpartAccountName,
          t.creditCardName,
          t.paymentMethodName
        ]
          .filter(Boolean)
          .join(' ')
          .toLowerCase();
        if (!haystack.includes(term)) return false;
      }

      return true;
    });

    const dir = this.sortDirection === 'asc' ? 1 : -1;
    return filtered.sort((a, b) => {
      let cmp = 0;
      switch (this.sortField) {
        case 'date':
          cmp = new Date(a.date).getTime() - new Date(b.date).getTime();
          break;
        case 'amount':
          cmp = (Number(a.amount) || 0) - (Number(b.amount) || 0);
          break;
        case 'description':
          cmp = (a.description || '').localeCompare(b.description || '', 'pt-BR');
          break;
        case 'type': {
          const typeA = (a.isTransfer || a.transferGroupId) ? 4 : a.type;
          const typeB = (b.isTransfer || b.transferGroupId) ? 4 : b.type;
          cmp = typeA - typeB;
          break;
        }
      }
      if (cmp !== 0) return cmp * dir;
      return (a.id - b.id) * dir;
    });
  }

  getFilteredTotals(): { income: number; expenses: number; net: number; cardPurchases: number } {
    const isConsolidated = this.api.getSelectedAccountId() === null;
    let income = 0;
    let expenses = 0;
    let cardPurchases = 0;

    for (const t of this.getFilteredTransactions()) {
      const amt = Number(t.amount) || 0;
      const isTransfer = !!(t.isTransfer || t.transferGroupId);

      if (t.paymentMethod === 2 && !t.isInvoicePayment && t.id > 0) {
        cardPurchases += t.type === 1 ? -amt : amt;
      }

      if (isConsolidated && isTransfer) {
        continue;
      }

      if (t.type === 1 && t.paymentMethod !== 2) {
        income += amt;
      } else if ((t.type === 2 || t.type === 3) && (t.paymentMethod !== 2 || t.isInvoicePayment || t.id < 0)) {
        expenses += amt;
      }
    }

    return {
      income,
      expenses,
      net: income - expenses,
      cardPurchases
    };
  }

  trackByTransactionId(_index: number, t: Transaction): number {
    return t.id;
  }
}
