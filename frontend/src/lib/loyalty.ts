import { getLoyaltySettings } from '../api/masters';
import type { LoyaltySettingsDto } from '../api/types';

export type MemberGrade = 'Platinum' | 'Gold' | 'Silver';

export const MEMBER_GRADES: MemberGrade[] = ['Platinum', 'Gold', 'Silver'];

/** Rs. spent that earns 1 loyalty point, per grade (built-in fallback — the
 * server row is the source of truth once it exists). */
export const DEFAULT_EARN_RATES: Record<MemberGrade, number> = {
  Platinum: 200,
  Gold: 250,
  Silver: 300,
};

/** Rs. value of 1 loyalty point, per grade (used only for the Members redeem
 * dialog's conversion — a redeem just deducts points). */
export const DEFAULT_REDEEM_VALUES: Record<MemberGrade, number> = {
  Platinum: 1,
  Gold: 1,
  Silver: 1,
};

/** The full scheme, keyed by grade for convenient lookups. */
export interface LoyaltyScheme {
  earnRates: Record<MemberGrade, number>;
  redeemValues: Record<MemberGrade, number>;
}

const FALLBACK_SCHEME: LoyaltyScheme = {
  earnRates: { ...DEFAULT_EARN_RATES },
  redeemValues: { ...DEFAULT_REDEEM_VALUES },
};

export function schemeFromServer(dto: LoyaltySettingsDto): LoyaltyScheme {
  return {
    earnRates: {
      Platinum: dto.platinumEarnRate,
      Gold: dto.goldEarnRate,
      Silver: dto.silverEarnRate,
    },
    redeemValues: {
      Platinum: dto.platinumRedeemRsPerPoint,
      Gold: dto.goldRedeemRsPerPoint,
      Silver: dto.silverRedeemRsPerPoint,
    },
  };
}

/** Loads the company-wide scheme from the server. Falls back to the built-in
 * defaults if the server has no row yet (it auto-creates one on first GET). */
export async function loadScheme(): Promise<LoyaltyScheme> {
  try {
    return schemeFromServer(await getLoyaltySettings());
  } catch {
    return { ...FALLBACK_SCHEME };
  }
}

export function gradeEarnRate(scheme: LoyaltyScheme, grade: string | null | undefined): number | null {
  if (grade && MEMBER_GRADES.includes(grade as MemberGrade)) return scheme.earnRates[grade as MemberGrade];
  return null;
}

export function gradeRedeemValue(scheme: LoyaltyScheme, grade: string | null | undefined): number | null {
  if (grade && MEMBER_GRADES.includes(grade as MemberGrade)) return scheme.redeemValues[grade as MemberGrade];
  return null;
}

/** "Earns 1 point per Rs 200" */
export function gradeRateLabel(scheme: LoyaltyScheme, grade: string | null | undefined): string | null {
  const rate = gradeEarnRate(scheme, grade);
  return rate != null ? `Earns 1 point per Rs ${rate}` : null;
}

/** Exact points earned for an amount (e.g. 450/200 = 2.25), 0 if no grade. */
export function pointsForAmount(scheme: LoyaltyScheme, grade: string | null | undefined, amount: number): number {
  const rate = gradeEarnRate(scheme, grade);
  if (rate == null || amount <= 0) return 0;
  return Math.round((amount / rate) * 100) / 100;
}