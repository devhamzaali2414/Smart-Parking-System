# src/backend/fuzzy.py
# REAL fuzzy logic + memberships for UI

# -----------------------------
# Membership functions
# -----------------------------
def low(x: float) -> float:
    if x <= 0.3:
        return 1.0
    if 0.3 < x < 0.5:
        return (0.5 - x) / 0.2
    return 0.0


def medium(x: float) -> float:
    if 0.3 < x < 0.5:
        return (x - 0.3) / 0.2
    if 0.5 <= x <= 0.7:
        return (0.7 - x) / 0.2
    return 0.0


def high(x: float) -> float:
    if x >= 0.7:
        return 1.0
    if 0.5 < x < 0.7:
        return (x - 0.5) / 0.2
    return 0.0


# -----------------------------
# Main fuzzy computation
# -----------------------------
def compute_zone_crowdiness(
    occupied_slots: int,
    total_slots: int,
    return_memberships: bool = True
):
    ratio = (occupied_slots / total_slots) if total_slots else 0.0

    mu_low = low(ratio)
    mu_med = medium(ratio)
    mu_high = high(ratio)

    # Mamdani-style defuzzification (weighted average)
    numerator = (mu_low * 0.2) + (mu_med * 0.5) + (mu_high * 0.8)
    denominator = mu_low + mu_med + mu_high
    crowdiness_score = numerator / denominator if denominator > 0 else 0.0

    if return_memberships:
        return {
            "score": round(crowdiness_score, 3),
            "members": {
                "low": round(mu_low, 3),
                "med": round(mu_med, 3),
                "high": round(mu_high, 3),
            }
        }

    return round(crowdiness_score, 3)
