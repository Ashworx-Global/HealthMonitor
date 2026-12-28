package app.healthmonitor.companion.ui

import app.healthmonitor.companion.model.NutritionCategory
import app.healthmonitor.companion.model.NutritionEntry
import org.junit.Assert.assertEquals
import org.junit.Test

class DayTotalsTest {
    private fun entry(name: String, category: NutritionCategory, ml: Int? = null, kcal: Int? = null) =
        NutritionEntry("id-$name-$ml-$kcal", name, category, "2026-12-28T10:00:00Z", ml, null, null, kcal)

    @Test fun addsKnownCaloriesAndWaterAndSaysWhatIsMissing() {
        val log = listOf(
            entry("Chicken breast", NutritionCategory.FOOD, kcal = 165),
            entry("Water", NutritionCategory.DRINK, ml = 250, kcal = 0),
            entry("Water", NutritionCategory.DRINK, ml = 250, kcal = 0),
            entry("Toast", NutritionCategory.FOOD),
        )
        assertEquals("165 kcal · water 500 ml (1 without calories)", dayTotals(log))
    }

    @Test fun unknownCaloriesAreNeverCountedAsZero() {
        assertEquals("No calories set on these items", dayTotals(listOf(entry("Toast", NutritionCategory.FOOD))))
    }
}
