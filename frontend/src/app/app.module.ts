import { NgModule } from '@angular/core';
import { BrowserModule } from '@angular/platform-browser';
import { FormsModule } from '@angular/forms';
import { HttpClientModule, HTTP_INTERCEPTORS } from '@angular/common/http';

import { AppRoutingModule } from './app-routing.module';
import { AppComponent } from './app.component';
import { NavbarComponent } from './components/navbar/navbar.component';
import { LoginComponent } from './components/login/login.component';
import { RegisterComponent } from './components/register/register.component';
import { ForgotPasswordComponent } from './components/forgot-password/forgot-password.component';
import { DashboardComponent } from './components/dashboard/dashboard.component';
import { MonthlyFlowComponent } from './components/monthly-flow/monthly-flow.component';
import { EconomyReportComponent } from './components/economy-report/economy-report.component';
import { TransactionModalComponent } from './components/transaction-modal/transaction-modal.component';
import { InitialBalanceModalComponent } from './components/initial-balance-modal/initial-balance-modal.component';
import { ResetModalComponent } from './components/reset-modal/reset-modal.component';
import { CategoriesComponent } from './components/categories/categories.component';
import { CreditCardsComponent } from './components/credit-cards/credit-cards.component';
import { AccountsComponent } from './components/accounts/accounts.component';
import { GoalsDebtsComponent } from './components/goals-debts/goals-debts.component';
import { NubankImportModalComponent } from './components/nubank-import-modal/nubank-import-modal.component';
import { CurrencyMaskDirective } from './directives/currency-mask.directive';
import { JwtInterceptor } from './services/jwt.interceptor';

@NgModule({
  declarations: [
    AppComponent,
    NavbarComponent,
    LoginComponent,
    RegisterComponent,
    ForgotPasswordComponent,
    DashboardComponent,
    MonthlyFlowComponent,
    EconomyReportComponent,
    TransactionModalComponent,
    InitialBalanceModalComponent,
    ResetModalComponent,
    CategoriesComponent,
    CreditCardsComponent,
    AccountsComponent,
    GoalsDebtsComponent,
    NubankImportModalComponent,
    CurrencyMaskDirective
  ],
  imports: [
    BrowserModule,
    AppRoutingModule,
    FormsModule,
    HttpClientModule
  ],
  providers: [
    { provide: HTTP_INTERCEPTORS, useClass: JwtInterceptor, multi: true }
  ],
  bootstrap: [AppComponent]
})
export class AppModule { }
