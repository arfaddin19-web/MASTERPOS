namespace MasterPOS.Application.Setup;

public interface ISetupService
{
    Task<SetupStatusResponse> GetStatusAsync(CancellationToken ct = default);
    Task<SetupCompanyResponse> CompleteSetupAsync(SetupCompanyRequest request, CancellationToken ct = default);

    /// <summary>
    /// Cloud onboarding: provisions an ADDITIONAL tenant on a host that
    /// already has companies (SAAS-ROADMAP Phase 1). Unlike
    /// <see cref="CompleteSetupAsync"/> this is repeatable and requires an
    /// org code, because on a shared Cloud host the slug is how the login
    /// form decides which company a credential belongs to.
    ///
    /// CLOUD ONLY — the caller (OnboardingController) must gate this on
    /// Deployment:Mode. Creating a second company on an OnPrem install would
    /// break its single-company assumption: AuthService's unscoped username
    /// lookup would then match two rows (§4.6).
    /// </summary>
    Task<SetupCompanyResponse> OnboardCompanyAsync(OnboardCompanyRequest request, CancellationToken ct = default);
}
