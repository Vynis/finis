import { Directive, ElementRef, forwardRef, HostListener, Input, Renderer2 } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';

@Directive({
  selector: 'input[appCurrencyMask]',
  providers: [
    {
      provide: NG_VALUE_ACCESSOR,
      useExisting: forwardRef(() => CurrencyMaskDirective),
      multi: true
    }
  ]
})
export class CurrencyMaskDirective implements ControlValueAccessor {
  @Input() allowNegative = false;

  private onChange: (value: number | null) => void = () => {};
  private onTouched: () => void = () => {};
  private isNegative = false;
  private isHandlingPaste = false;

  constructor(private el: ElementRef<HTMLInputElement>, private renderer: Renderer2) {
    this.renderer.setAttribute(this.el.nativeElement, 'inputmode', 'numeric');
  }

  writeValue(value: number | string | null | undefined): void {
    if (value === null || value === undefined || value === '') {
      this.isNegative = false;
      this.setDisplayValue('');
      return;
    }

    const num = typeof value === 'string' ? Number(value) : value;
    if (Number.isNaN(num)) {
      this.isNegative = false;
      this.setDisplayValue('');
      return;
    }

    this.isNegative = this.allowNegative && num < 0;
    const absCents = Math.round(Math.abs(num) * 100);
    this.setDisplayValue(this.formatCents(absCents, this.isNegative));
  }

  registerOnChange(fn: (value: number | null) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.onTouched = fn;
  }

  setDisabledState(isDisabled: boolean): void {
    this.renderer.setProperty(this.el.nativeElement, 'disabled', isDisabled);
  }

  @HostListener('focus')
  onFocus(): void {
    this.moveCaretToEnd();
  }

  @HostListener('blur')
  onBlur(): void {
    this.onTouched();
  }

  @HostListener('keydown', ['$event'])
  onKeyDown(event: KeyboardEvent): void {
    if (this.allowNegative && (event.key === '-' || event.key === '+')) {
      event.preventDefault();
      this.isNegative = event.key === '-';
      const digits = this.extractDigits(this.el.nativeElement.value);
      if (!digits) return;
      const cents = parseInt(digits, 10);
      this.applyCents(cents);
    }
  }

  @HostListener('paste', ['$event'])
  onPaste(event: ClipboardEvent): void {
    const pasted = event.clipboardData?.getData('text');
    if (!pasted) return;

    const parsed = this.parsePastedCurrency(pasted);
    if (parsed === null) return;

    event.preventDefault();
    this.isHandlingPaste = true;
    this.isNegative = this.allowNegative && parsed < 0;
    const cents = Math.round(Math.abs(parsed) * 100);
    this.applyCents(cents);
    this.isHandlingPaste = false;
  }

  @HostListener('input', ['$event'])
  onInput(event: Event): void {
    if (this.isHandlingPaste) return;

    const inputEl = this.el.nativeElement;
    const raw = inputEl.value;
    const inputType = (event as InputEvent).inputType;

    if (this.allowNegative && raw.includes('-')) {
      this.isNegative = true;
    } else if (!raw.trim()) {
      this.isNegative = false;
    }

    const digits = this.extractDigits(raw);
    if (!digits) {
      this.isNegative = false;
      this.setDisplayValue('');
      this.onChange(null);
      return;
    }

    const cents = parseInt(digits, 10);
    if (cents === 0 && inputType && inputType.startsWith('delete')) {
      this.isNegative = false;
      this.setDisplayValue('');
      this.onChange(null);
      return;
    }

    this.applyCents(cents);
  }

  private applyCents(cents: number): void {
    const signedValue = (this.isNegative ? -cents : cents) / 100;
    this.setDisplayValue(this.formatCents(cents, this.isNegative));
    this.onChange(signedValue);
    this.moveCaretToEnd();
  }

  private extractDigits(text: string): string {
    return text.replace(/\D/g, '').slice(0, 13);
  }

  private formatCents(cents: number, negative: boolean): string {
    const absValue = cents / 100;
    const formatted = absValue.toLocaleString('pt-BR', {
      minimumFractionDigits: 2,
      maximumFractionDigits: 2
    });
    return negative && cents > 0 ? `-${formatted}` : formatted;
  }

  private parsePastedCurrency(raw: string): number | null {
    const cleaned = raw.trim().replace(/[^\d.,-]/g, '');
    if (!cleaned) return null;

    const negative = cleaned.startsWith('-');
    const unsigned = cleaned.replace(/-/g, '');
    const lastComma = unsigned.lastIndexOf(',');
    const lastDot = unsigned.lastIndexOf('.');

    let normalized = unsigned;
    if (lastComma > -1 && lastDot > -1) {
      normalized = lastComma > lastDot
        ? unsigned.replace(/\./g, '').replace(',', '.')
        : unsigned.replace(/,/g, '');
    } else if (lastComma > -1) {
      const decimals = unsigned.length - lastComma - 1;
      normalized = decimals <= 2
        ? unsigned.replace(',', '.')
        : unsigned.replace(/,/g, '');
    } else if (lastDot > -1) {
      const decimals = unsigned.length - lastDot - 1;
      normalized = decimals <= 2
        ? unsigned
        : unsigned.replace(/\./g, '');
    }

    const num = Number(normalized);
    if (Number.isNaN(num)) return null;
    return negative ? -num : num;
  }

  private setDisplayValue(val: string): void {
    this.renderer.setProperty(this.el.nativeElement, 'value', val);
  }

  private moveCaretToEnd(): void {
    const el = this.el.nativeElement;
    const len = el.value.length;
    setTimeout(() => {
      if (document.activeElement === el) {
        el.setSelectionRange(len, len);
      }
    });
  }
}
