namespace EtsyMarketPlace.Application.Features.Admin.Commands.ResetUserPassword;

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using EtsyMarketPlace.Application.Auth;
using EtsyMarketPlace.Application.Common.Models;
using MediatR;

public class ResetUserPasswordCommandHandler(
    IUserRepository userRepo,
    IIdentityAuthService? identityAuthService = null
) : IRequestHandler<ResetUserPasswordCommandRequest, ServiceResponse>
{
    public async Task<ServiceResponse> Handle(ResetUserPasswordCommandRequest request, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return ServiceResponse.CreateError(ResponseMessage.OperationCancelled, HttpStatusCode.RequestTimeout);

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 6)
        {
            return ServiceResponse.CreateError("Yeni şifre en az 6 karakter olmalıdır.", HttpStatusCode.BadRequest);
        }

        var existingUser = await userRepo.GetByIdAsync(request.Id, cancellationToken);
        if (existingUser == null)
        {
            return ServiceResponse.CreateNotFound("Kullanıcı bulunamadı.");
        }

        if (identityAuthService is not null)
        {
            var identityResult = await identityAuthService.ResetPasswordAsync(request.Id, request.NewPassword, cancellationToken);
            if (!identityResult.Succeeded)
            {
                return ServiceResponse.CreateError(
                    identityResult.ErrorMessage ?? "Şifre güncellenemedi.",
                    identityResult.StatusCode);
            }
        }
        else
        {
            var (hash, salt) = PasswordHasher.HashPassword(request.NewPassword);
            await userRepo.UpdatePasswordAsync(request.Id, hash, salt, cancellationToken);
        }

        await userRepo.AddAuditLogAsync(
            new AuditLogEntry(
                0,
                request.AdminId ?? "admin",
                request.AdminName ?? "Admin",
                "ResetUserPassword",
                $"Kullanıcı şifresi yönetici tarafından güncellendi: {existingUser.Username}",
                request.RemoteIpAddress,
                DateTimeOffset.UtcNow),
            cancellationToken);

        return ServiceResponse.CreateSuccess("Kullanıcı şifresi başarıyla güncellendi.", new { success = true, userId = existingUser.Id, username = existingUser.Username });
    }
}
