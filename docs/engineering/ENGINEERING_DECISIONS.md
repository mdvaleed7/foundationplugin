# Decisions | 2026-12-13

Keep the prototype explicitly marked as demo. Resolve FoundationDecision from Core.Selection in Drawing. Do not build a live import around an assumed axis convention. Store each concurrent reaction vector with its node, case, step, origin, units and sign definition.

Reaction.Fz is the action on the footing in kN, positive in compression. Do not infer this sign from raw ETABS axes. HasUplift means a strictly negative resultant including estimated weight. Non-positive applied Fz still requires manual review, even where estimated weight offsets uplift. Automatic selection and sizing are for compression only.
