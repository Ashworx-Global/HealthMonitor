package app.healthmonitor.companion.model

import org.json.JSONArray
import org.json.JSONObject

enum class NutritionCategory(val wire: String) {
    DRINK("drink"), FOOD("food");
    companion object { fun of(wire: String?) = entries.firstOrNull { it.wire == wire } ?: DRINK }
}

/** A serving size. Foods can have no volume; logging one then records the label itself ("1 breast") as the quantity. */
data class ServingOption(val label: String, val volumeMl: Int?, val calories: Int? = null)
data class NutritionPreset(val id: String, val name: String, val category: NutritionCategory, val servings: List<ServingOption>)
data class MealTemplateItem(val name: String, val volumeMl: Int? = null, val quantity: String? = null, val calories: Int? = null)
data class MealTemplate(val id: String, val name: String, val items: List<MealTemplateItem>)
data class NutritionLibrary(val presets: List<NutritionPreset> = emptyList(), val mealTemplates: List<MealTemplate> = emptyList())

data class NutritionEntry(
    val id: String,
    val name: String,
    val category: NutritionCategory,
    val loggedAt: String,
    val volumeMl: Int? = null,
    val quantity: String? = null,
    val templateId: String? = null,
    /** Calories for this entry when the quick-add item had them. Unknown stays null; it is never counted as zero. */
    val calories: Int? = null,
    val synced: Boolean = false,
    val syncError: String? = null,
) {
    val amountLabel: String get() = listOfNotNull(volumeMl?.let { "$it ml" } ?: quantity, calories?.let { "$it kcal" }).joinToString(" · ")
}

/** A starter library shown before the first sync with a paired computer, or if a sync has never completed. */
val DEFAULT_NUTRITION_LIBRARY = NutritionLibrary(
    presets = listOf(
        NutritionPreset("water", "Water", NutritionCategory.DRINK, listOf(ServingOption("Glass", 250, 0), ServingOption("Tin", 330, 0))),
        NutritionPreset("coffee", "Coffee", NutritionCategory.DRINK, listOf(ServingOption("Cup", 250))),
        NutritionPreset("coke", "Coke", NutritionCategory.DRINK, listOf(ServingOption("Tin", 330), ServingOption("Glass", 250))),
        NutritionPreset("coke-zero", "Coke Zero", NutritionCategory.DRINK, listOf(ServingOption("Tin", 330), ServingOption("Glass", 250))),
        NutritionPreset("zip", "Zip", NutritionCategory.DRINK, listOf(ServingOption("Tin", 330), ServingOption("Glass", 250))),
        NutritionPreset("zip-zero", "Zip Zero", NutritionCategory.DRINK, listOf(ServingOption("Tin", 330), ServingOption("Glass", 250))),
    ),
)

private fun JSONObject.optStringOrNull(key: String) = if (has(key) && !isNull(key)) getString(key) else null
private fun JSONObject.optIntOrNull(key: String) = if (has(key) && !isNull(key)) getInt(key) else null

fun NutritionEntry.toStorageJson(): JSONObject = JSONObject().apply {
    put("id", id); put("name", name); put("category", category.wire); put("loggedAt", loggedAt)
    volumeMl?.let { put("volumeMl", it) }; quantity?.let { put("quantity", it) }; templateId?.let { put("templateId", it) }; calories?.let { put("calories", it) }
    put("synced", synced); syncError?.let { put("syncError", it) }
}
fun nutritionEntryFromStorage(json: JSONObject): NutritionEntry = NutritionEntry(
    id = json.getString("id"),
    name = json.optString("name", ""),
    category = NutritionCategory.of(json.optStringOrNull("category")),
    loggedAt = json.getString("loggedAt"),
    volumeMl = json.optIntOrNull("volumeMl"),
    quantity = json.optStringOrNull("quantity"),
    templateId = json.optStringOrNull("templateId"),
    calories = json.optIntOrNull("calories"),
    synced = json.optBoolean("synced", false),
    syncError = json.optStringOrNull("syncError"),
)

/** Exactly what Health Monitor's validateNutritionEntry() expects. */
fun NutritionEntry.toWireJson(): JSONObject = JSONObject().apply {
    put("schemaVersion", 1); put("id", id); put("name", name); put("category", category.wire); put("loggedAt", loggedAt)
    volumeMl?.let { put("volumeMl", it) }; quantity?.let { put("quantity", it) }; templateId?.let { put("templateId", it) }; calories?.let { put("calories", it) }
}

fun nutritionLibraryFromJson(json: JSONObject): NutritionLibrary {
    val presets = json.optJSONArray("presets")?.let { list ->
        (0 until list.length()).map { i ->
            val p = list.getJSONObject(i)
            val servings = p.optJSONArray("servings")?.let { s -> (0 until s.length()).map { j -> s.getJSONObject(j).let { ServingOption(it.optString("label", "Serving"), it.optIntOrNull("volumeMl"), it.optIntOrNull("calories")) } } } ?: emptyList()
            NutritionPreset(p.optString("id", p.optString("name")), p.optString("name", "Item"), NutritionCategory.of(p.optStringOrNull("category")), servings)
        }
    } ?: emptyList()
    val templates = json.optJSONArray("mealTemplates")?.let { list ->
        (0 until list.length()).map { i ->
            val t = list.getJSONObject(i)
            val items = t.optJSONArray("items")?.let { its -> (0 until its.length()).map { j -> its.getJSONObject(j).let { MealTemplateItem(it.optString("name", ""), it.optIntOrNull("volumeMl"), it.optStringOrNull("quantity"), it.optIntOrNull("calories")) } } } ?: emptyList()
            MealTemplate(t.optString("id", t.optString("name")), t.optString("name", "Meal"), items)
        }
    } ?: emptyList()
    return NutritionLibrary(presets, templates)
}
fun NutritionLibrary.toStorageJson(): JSONObject = JSONObject().apply {
    put("presets", JSONArray(presets.map { p -> JSONObject().put("id", p.id).put("name", p.name).put("category", p.category.wire).put("servings", JSONArray(p.servings.map { JSONObject().put("label", it.label).also { o -> it.volumeMl?.let { v -> o.put("volumeMl", v) }; it.calories?.let { c -> o.put("calories", c) } } })) }))
    put("mealTemplates", JSONArray(mealTemplates.map { t -> JSONObject().put("id", t.id).put("name", t.name).put("items", JSONArray(t.items.map { JSONObject().put("name", it.name).also { o -> it.volumeMl?.let { v -> o.put("volumeMl", v) } }.also { o -> it.quantity?.let { q -> o.put("quantity", q) } }.also { o -> it.calories?.let { c -> o.put("calories", c) } } })) }))
}
