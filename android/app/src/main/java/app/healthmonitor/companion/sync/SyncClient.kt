package app.healthmonitor.companion.sync

import app.healthmonitor.companion.model.NutritionEntry
import app.healthmonitor.companion.model.NutritionLibrary
import app.healthmonitor.companion.model.Workout
import app.healthmonitor.companion.model.nutritionLibraryFromJson
import app.healthmonitor.companion.model.toWireJson
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.SocketTimeoutException
import java.net.URL

const val COMPANION_PORT = 47321
private const val DISCOVERY_PORT = 47322
private const val DISCOVERY_MESSAGE = "HEALTHMONITOR_DISCOVER_V1"

data class Pairing(val host: String, val port: Int, val token: String, val serverId: String, val serverName: String)
data class FoundComputer(val name: String, val host: String, val port: Int, val serverId: String)
/** An app update the computer has pushed; sha256 is a content fingerprint of the APK, not a version number. */
data class PendingUpdate(val sha256: String, val size: Long, val pushedAt: String, val versionCode: Long = 0)
data class ServerCheck(val name: String, val update: PendingUpdate?)
/** [status] is what the computer answered, or null if it could not be reached. */
class SyncException(message: String, val status: Int? = null) : Exception(message)

/** Talks to the Health Monitor desktop app on the local network (or over USB via `adb reverse`). */
object SyncClient {
    /** Ask every Health Monitor on this Wi-Fi to answer; returns those that replied within the time limit. */
    suspend fun discover(timeoutMs: Long = 2000): List<FoundComputer> = withContext(Dispatchers.IO) {
        val found = linkedMapOf<String, FoundComputer>()
        DatagramSocket().use { socket ->
            socket.broadcast = true
            socket.soTimeout = 300
            val message = DISCOVERY_MESSAGE.toByteArray()
            val deadline = System.currentTimeMillis() + timeoutMs
            var nextSend = 0L
            val buffer = ByteArray(2048)
            while (System.currentTimeMillis() < deadline) {
                if (System.currentTimeMillis() >= nextSend) {
                    runCatching { socket.send(DatagramPacket(message, message.size, InetAddress.getByName("255.255.255.255"), DISCOVERY_PORT)) }
                    nextSend = System.currentTimeMillis() + 700
                }
                val packet = DatagramPacket(buffer, buffer.size)
                try { socket.receive(packet) } catch (_: SocketTimeoutException) { continue }
                runCatching {
                    val json = JSONObject(String(packet.data, 0, packet.length))
                    if (json.optString("app") == "HealthMonitor") {
                        val host = packet.address.hostAddress ?: return@runCatching
                        found[json.getString("serverId")] = FoundComputer(json.optString("name", host), host, json.optInt("port", COMPANION_PORT), json.getString("serverId"))
                    }
                }
            }
        }
        found.values.toList()
    }

    suspend fun pair(host: String, port: Int, code: String, deviceName: String): Pairing = withContext(Dispatchers.IO) {
        val reply = request("POST", host, port, "/v1/pair", null, JSONObject().put("code", code).put("deviceName", deviceName))
        Pairing(host, port, reply.getString("token"), reply.getString("serverId"), reply.optString("name", host))
    }

    suspend fun check(p: Pairing): ServerCheck = withContext(Dispatchers.IO) {
        val reply = request("GET", p.host, p.port, "/v1/status", p.token, null)
        val update = reply.optJSONObject("update")?.let { PendingUpdate(it.getString("sha256"), it.optLong("size"), it.optString("pushedAt"), it.optLong("versionCode")) }
        ServerCheck(reply.optString("name", p.serverName), update)
    }

    /** Upload workouts; returns per-workout error messages (null = archived). */
    suspend fun upload(p: Pairing, workouts: List<Workout>): Map<String, String?> = withContext(Dispatchers.IO) {
        val reply = request("POST", p.host, p.port, "/v1/workouts", p.token, JSONObject().put("workouts", JSONArray(workouts.map { it.toWireJson() })))
        val results = reply.getJSONArray("results")
        (0 until results.length()).associate { i -> results.getJSONObject(i).let { r -> r.getString("id") to (if (r.has("error")) r.getString("error") else null) } }
    }

    /** Upload logged food/drink; returns per-entry error messages (null = archived). */
    suspend fun uploadNutrition(p: Pairing, entries: List<NutritionEntry>): Map<String, String?> = withContext(Dispatchers.IO) {
        val reply = request("POST", p.host, p.port, "/v1/nutrition", p.token, JSONObject().put("entries", JSONArray(entries.map { it.toWireJson() })))
        val results = reply.getJSONArray("results")
        (0 until results.length()).associate { i -> results.getJSONObject(i).let { r -> r.getString("id") to (if (r.has("error")) r.getString("error") else null) } }
    }

    /** Upload nights of sleep read from Health Connect; returns per-night error messages (null = archived). */
    suspend fun uploadSleep(p: Pairing, nights: List<SleepNight>): Map<String, String?> = withContext(Dispatchers.IO) {
        val reply = request("POST", p.host, p.port, "/v1/sleep", p.token, JSONObject().put("sessions", JSONArray(nights.map { it.toWireJson() })))
        val results = reply.getJSONArray("results")
        (0 until results.length()).associate { i -> results.getJSONObject(i).let { r -> r.getString("id") to (if (r.has("error")) r.getString("error") else null) } }
    }

    /** Tell the computer what was deleted here; returns per-item error messages (null = gone). Null instead of a map means the computer is too old to be told. */
    suspend fun delete(p: Pairing, deletions: List<Deletion>): Map<String, String?>? = withContext(Dispatchers.IO) {
        val reply = try { request("POST", p.host, p.port, "/v1/deletions", p.token, JSONObject().put("deletions", deletionsToJson(deletions))) }
        catch (e: SyncException) { if (e.status == 404) return@withContext null else throw e }
        val results = reply.getJSONArray("results")
        (0 until results.length()).associate { i -> results.getJSONObject(i).let { r -> r.getString("id") to (if (r.has("error")) r.getString("error") else null) } }
    }

    /** Pull the quick-add presets and meal combos configured on the computer. */
    suspend fun fetchNutritionLibrary(p: Pairing): NutritionLibrary = withContext(Dispatchers.IO) {
        nutritionLibraryFromJson(request("GET", p.host, p.port, "/v1/nutrition-library", p.token, null))
    }

    /** Downloads the pushed APK to `destination`. Throws on anything other than a 2xx response. */
    suspend fun downloadUpdate(p: Pairing, destination: File): Unit = withContext(Dispatchers.IO) {
        val hostPart = if (p.host.contains(':')) "[${p.host}]" else p.host
        val connection = URL("http://$hostPart:${p.port}/v1/update/apk").openConnection() as HttpURLConnection
        try {
            connection.requestMethod = "GET"
            connection.connectTimeout = 4000
            connection.readTimeout = 30000
            connection.setRequestProperty("authorization", "Bearer ${p.token}")
            val status = connection.responseCode
            if (status !in 200..299) {
                val text = connection.errorStream?.bufferedReader()?.use { it.readText() } ?: ""
                val json = runCatching { JSONObject(text) }.getOrElse { JSONObject() }
                throw SyncException(json.optString("error").ifBlank { "Health Monitor answered with HTTP $status" })
            }
            connection.inputStream.use { input -> destination.outputStream().use { output -> input.copyTo(output) } }
        } catch (e: SyncException) { throw e
        } catch (e: java.io.IOException) {
            throw SyncException("Can't reach Health Monitor at ${p.host}:${p.port}. Is the computer on, the app open, and the phone on the same Wi-Fi?")
        } finally { connection.disconnect() }
    }

    private fun request(method: String, host: String, port: Int, path: String, token: String?, body: JSONObject?): JSONObject {
        val hostPart = if (host.contains(':')) "[$host]" else host
        val connection = URL("http://$hostPart:$port$path").openConnection() as HttpURLConnection
        try {
            connection.requestMethod = method
            connection.connectTimeout = 4000
            connection.readTimeout = 20000
            connection.setRequestProperty("accept", "application/json")
            token?.let { connection.setRequestProperty("authorization", "Bearer $it") }
            if (body != null) {
                connection.doOutput = true
                connection.setRequestProperty("content-type", "application/json; charset=utf-8")
                connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
            }
            val status = connection.responseCode
            val text = (if (status in 200..299) connection.inputStream else connection.errorStream)?.bufferedReader()?.use { it.readText() } ?: ""
            val json = runCatching { JSONObject(text) }.getOrElse { JSONObject() }
            if (status !in 200..299) throw SyncException(json.optString("error").ifBlank { "Health Monitor answered with HTTP $status" }, status)
            return json
        } catch (e: SyncException) { throw e
        } catch (e: java.io.IOException) {
            throw SyncException("Can't reach Health Monitor at $host:$port. Is the computer on, the app open, and the phone on the same Wi-Fi?")
        } finally { connection.disconnect() }
    }
}
