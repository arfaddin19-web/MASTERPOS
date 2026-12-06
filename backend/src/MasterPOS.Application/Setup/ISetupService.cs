namespace MasterPOS.Application.Setup;

public interface ISetupService
{
    Task<SetupStatusResponse> GetStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// The single organisation on this install, for the login screen's
    /// "Signing in to …" line (PARITY D4: same form on both hosts).
    ///
    /// Deliberately mode-blind — the answer is "does the database hold one
    /// company", not "what does Deployment:Mode say", so the Cloud and OnPrem
    /// code paths are the same statement. Returns null when there is no
    /// company yet (pre-setup) or more than one (never guess a slug — see
    /// <see cref="LocalOrgInfo"/>). A single company whose row predates slug
    /// derivation still returns, with a null Slug.
    /// </summary>
    Task<LocalOrgInfo?> GetLocalOrgAsync(CancellationToken ct = default);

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
