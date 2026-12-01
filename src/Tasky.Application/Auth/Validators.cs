using FluentValidation;

namespace Tasky.Application.Auth;

internal static class Rules
{
    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty().WithMessage("El correo es obligatorio.")
        .MaximumLength(254).WithMessage("El correo no puede superar 254 caracteres.")
        .EmailAddress().WithMessage("El correo no tiene un formato válido.");

    public static IRuleBuilderOptions<T, string> ValidPassword<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty().WithMessage("La contraseña es obligatoria.")
        .MinimumLength(8).WithMessage("La contraseña debe tener al menos 8 caracteres.")
        .MaximumLength(128).WithMessage("La contraseña no puede superar 128 caracteres.")
        .Must(p => p.Any(char.IsLetter)).WithMessage("La contraseña debe incluir al menos una letra.")
        .Must(p => p.Any(char.IsDigit)).WithMessage("La contraseña debe incluir al menos un número.");
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("El nombre es obligatorio.")
            .MaximumLength(100).WithMessage("El nombre no puede superar 100 caracteres.")
            .Must(n => n == n.Trim()).WithMessage("El nombre no puede empezar ni terminar con espacios.");
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).ValidPassword();
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).NotEmpty().WithMessage("La contraseña es obligatoria.");
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator() => RuleFor(x => x.Email).ValidEmail();
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Token).NotEmpty().WithMessage("El token es obligatorio.");
        RuleFor(x => x.NewPassword).ValidPassword();
    }
}
