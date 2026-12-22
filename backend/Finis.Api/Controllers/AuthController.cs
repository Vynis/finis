using Finis.Api.Data;
using Finis.Api.DTOs;
using Finis.Api.Entities;
using Finis.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;

namespace Finis.Api.Controllers;

public class AuthController : BaseApiController
{
    private readonly FinisDbContext _context;
    private readonly ITokenService _tokenService;

    public AuthController(FinisDbContext context, ITokenService tokenService)
    {
        _context = context;
        _tokenService = tokenService;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponseDto>> Register([FromBody] RegisterRequestDto dto)
    {
        if (await _context.Users.AnyAsync(u => u.Email.ToLower() == dto.Email.ToLower()))
        {
            return BadRequest(new { message = "Este endereço de e-mail já está em uso." });
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);

        var user = new User
        {
            Name = dto.Name.Trim(),
            Email = dto.Email.Trim().ToLower(),
            PasswordHash = passwordHash,
            InitialBalance = dto.InitialBalance,
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        var token = _tokenService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            User = new UserProfileDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                InitialBalance = user.InitialBalance,
                CreatedAt = user.CreatedAt
            }
        });
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponseDto>> Login([FromBody] LoginRequestDto dto)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == dto.Email.Trim().ToLower());

        if (user == null || !BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash))
        {
            return Unauthorized(new { message = "E-mail ou senha inválidos." });
        }

        var token = _tokenService.GenerateToken(user);

        return Ok(new AuthResponseDto
        {
            Token = token,
            User = new UserProfileDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                InitialBalance = user.InitialBalance,
                CreatedAt = user.CreatedAt
            }
        });
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserProfileDto>> GetCurrentUser()
    {
        var userId = GetUserId();
        var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null)
        {
            return NotFound(new { message = "Usuário não encontrado." });
        }

        return Ok(new UserProfileDto
        {
            Id = user.Id,
            Name = user.Name,
            Email = user.Email,
            InitialBalance = user.InitialBalance,
            CreatedAt = user.CreatedAt
        });
    }

    [Authorize]
    [HttpPut("initial-balance")]
    public async Task<ActionResult<UserProfileDto>> UpdateInitialBalance([FromBody] UpdateBalanceRequestDto dto)
    {
        var userId = GetUserId();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null)
        {
            return NotFound(new { message = "Usuário não encontrado." });
        }

        user.InitialBalance = dto.InitialBalance;

        // Also update the primary account's initial balance if one exists
        var primaryAccount = await _context.Accounts
            .Where(a => a.UserId == userId && a.IsActive)
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync();

        if (primaryAccount != null)
        {
            primaryAccount.InitialBalance = dto.InitialBalance;
        }

        await _context.SaveChangesAsync();

        return Ok(new UserProfileDto
        {
            Id = user.Id,
            Name = user.Name,
            Email = user.Email,
            InitialBalance = user.InitialBalance,
            CreatedAt = user.CreatedAt
        });
    }

    [HttpPost("forgot-password")]
    public async Task<ActionResult> ForgotPassword([FromBody] ForgotPasswordRequestDto dto)
    {
        var email = dto.Email.Trim().ToLower();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email);

        if (user == null)
        {
            // Não revelamos se o e-mail existe ou não, por segurança
            return Ok(new { message = "Se este e-mail estiver cadastrado, um token de redefinição será gerado." });
        }

        var token = GenerateResetToken();
        user.ResetPasswordToken = token;
        user.ResetPasswordTokenExpires = DateTime.UtcNow.AddHours(1);

        await _context.SaveChangesAsync();

        // Em produção, este token seria enviado por e-mail.
        // Como não há envio de e-mail inicialmente, retornamos o token na resposta para o fluxo local.
        return Ok(new { message = "Token de redefinição gerado.", token });
    }

    [HttpPost("reset-password")]
    public async Task<ActionResult> ResetPassword([FromBody] ResetPasswordRequestDto dto)
    {
        var email = dto.Email.Trim().ToLower();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email);

        if (user == null || string.IsNullOrEmpty(user.ResetPasswordToken) || user.ResetPasswordTokenExpires == null || user.ResetPasswordTokenExpires < DateTime.UtcNow)
        {
            return BadRequest(new { message = "Token inválido ou expirado." });
        }

        if (user.ResetPasswordToken != dto.Token)
        {
            return BadRequest(new { message = "Token inválido." });
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);
        user.ResetPasswordToken = null;
        user.ResetPasswordTokenExpires = null;

        await _context.SaveChangesAsync();

        return Ok(new { message = "Senha redefinida com sucesso." });
    }

    private static string GenerateResetToken()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLower();
    }

    [Authorize]
    [HttpPost("reset-data")]
    public async Task<ActionResult<UserProfileDto>> ResetAllUserData()
    {
        var userId = GetUserId();
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null)
        {
            return NotFound(new { message = "Usuário não encontrado." });
        }

        // Delete all transactions of the user
        var userTransactions = await _context.Transactions
            .Where(t => t.UserId == userId)
            .ToListAsync();
        _context.Transactions.RemoveRange(userTransactions);

        // Delete custom categories of the user (preserve default ones where IsDefault is true)
        var userCategories = await _context.Categories
            .Where(c => c.UserId == userId && !c.IsDefault)
            .ToListAsync();
        _context.Categories.RemoveRange(userCategories);

        // Delete user credit cards
        var userCards = await _context.CreditCards
            .Where(c => c.UserId == userId)
            .ToListAsync();
        _context.CreditCards.RemoveRange(userCards);

        // Reset accounts: keep primary account with 0.00 initial balance, remove others
        var userAccounts = await _context.Accounts
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.Id)
            .ToListAsync();

        if (userAccounts.Any())
        {
            var first = userAccounts.First();
            first.InitialBalance = 0.00m;
            first.Name = "Conta Pessoal";
            first.Type = AccountType.Pessoal;

            if (userAccounts.Count > 1)
            {
                _context.Accounts.RemoveRange(userAccounts.Skip(1));
            }
        }

        // Reset initial balance to 0.00
        user.InitialBalance = 0.00m;

        await _context.SaveChangesAsync();

        return Ok(new UserProfileDto
        {
            Id = user.Id,
            Name = user.Name,
            Email = user.Email,
            InitialBalance = user.InitialBalance,
            CreatedAt = user.CreatedAt
        });
    }
}
