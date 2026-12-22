import { Component, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../services/auth.service';
import { ResetPasswordResponse } from '../../models/models';

@Component({
  selector: 'app-forgot-password',
  templateUrl: './forgot-password.component.html',
  styleUrls: ['./forgot-password.component.css']
})
export class ForgotPasswordComponent implements OnInit {
  email = '';
  token = '';
  newPassword = '';
  confirmPassword = '';
  loading = false;
  errorMessage = '';
  successMessage = '';
  step: 'email' | 'reset' = 'email';
  generatedToken = '';

  constructor(
    private authService: AuthService,
    private router: Router
  ) {}

  ngOnInit(): void {
    if (this.authService.isAuthenticated()) {
      this.router.navigate(['/dashboard']);
    }
  }

  onForgotPassword(): void {
    if (!this.email) {
      this.errorMessage = 'Por favor, informe seu e-mail.';
      return;
    }

    this.loading = true;
    this.errorMessage = '';
    this.successMessage = '';

    this.authService.forgotPassword(this.email).subscribe({
      next: (res: ResetPasswordResponse) => {
        this.loading = false;
        this.successMessage = res.message;
        // Armazena o token retornado pelo backend para uso no fluxo local
        this.generatedToken = res.token || '';
        if (this.generatedToken) {
          this.step = 'reset';
        }
      },
      error: err => {
        this.loading = false;
        this.errorMessage = err.error?.message || 'Erro ao solicitar redefinição de senha.';
      }
    });
  }

  onResetPassword(): void {
    if (!this.newPassword || !this.confirmPassword) {
      this.errorMessage = 'Por favor, preencha a nova senha e a confirmação.';
      return;
    }

    if (this.newPassword.length < 6) {
      this.errorMessage = 'A senha deve ter pelo menos 6 caracteres.';
      return;
    }

    if (this.newPassword !== this.confirmPassword) {
      this.errorMessage = 'As senhas não coincidem.';
      return;
    }

    this.loading = true;
    this.errorMessage = '';
    this.successMessage = '';

    this.authService.resetPassword(this.email, this.generatedToken, this.newPassword).subscribe({
      next: () => {
        this.loading = false;
        this.successMessage = 'Senha redefinida com sucesso. Faça login com a nova senha.';
        setTimeout(() => {
          this.router.navigate(['/login']);
        }, 2000);
      },
      error: err => {
        this.loading = false;
        this.errorMessage = err.error?.message || 'Erro ao redefinir senha.';
      }
    });
  }

  backToLogin(): void {
    this.router.navigate(['/login']);
  }
}
