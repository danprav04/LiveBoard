package me.danprav.liveboard.core.settings

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import me.danprav.liveboard.core.model.AppSettings
import me.danprav.liveboard.core.model.SortMode
import me.danprav.liveboard.core.model.ThemeMode

private val Context.liveBoardDataStore: DataStore<Preferences> by preferencesDataStore(name = "liveboard_settings")

interface SettingsStore {
    val settings: Flow<AppSettings>
    suspend fun load(): AppSettings
    suspend fun update(transform: (AppSettings) -> AppSettings)
}

class DataStoreSettingsStore(
    private val context: Context
) : SettingsStore {

    private object Keys {
        val DEFAULT_FOLDER_URI = stringPreferencesKey("default_folder_uri")
        val OPEN_PICKER_ON_LAUNCH = booleanPreferencesKey("open_picker_on_launch")
        val LAST_WATCHED_FOLDER_URI = stringPreferencesKey("last_watched_folder_uri")
        val SORT_MODE = stringPreferencesKey("sort_mode")
        val THEME_MODE = stringPreferencesKey("theme_mode")
        val WATCH_SUBFOLDERS = booleanPreferencesKey("watch_subfolders")
        val KEEP_SCREEN_AWAKE = booleanPreferencesKey("keep_screen_awake")
    }

    override val settings: Flow<AppSettings> = context.liveBoardDataStore.data.map { prefs ->
        prefs.toAppSettings()
    }

    override suspend fun load(): AppSettings = settings.first()

    override suspend fun update(transform: (AppSettings) -> AppSettings) {
        context.liveBoardDataStore.edit { prefs ->
            val updated = transform(prefs.toAppSettings())
            if (updated.defaultFolderUri.isNullOrBlank()) {
                prefs.remove(Keys.DEFAULT_FOLDER_URI)
            } else {
                prefs[Keys.DEFAULT_FOLDER_URI] = updated.defaultFolderUri
            }
            prefs[Keys.OPEN_PICKER_ON_LAUNCH] = updated.openPickerOnLaunch
            if (updated.lastWatchedFolderUri.isNullOrBlank()) {
                prefs.remove(Keys.LAST_WATCHED_FOLDER_URI)
            } else {
                prefs[Keys.LAST_WATCHED_FOLDER_URI] = updated.lastWatchedFolderUri
            }
            prefs[Keys.SORT_MODE] = updated.sortMode.name
            prefs[Keys.THEME_MODE] = updated.themeMode.name
            prefs[Keys.WATCH_SUBFOLDERS] = updated.watchSubfolders
            prefs[Keys.KEEP_SCREEN_AWAKE] = updated.keepScreenAwake
        }
    }

    private fun Preferences.toAppSettings(): AppSettings = AppSettings(
        defaultFolderUri = this[Keys.DEFAULT_FOLDER_URI],
        openPickerOnLaunch = this[Keys.OPEN_PICKER_ON_LAUNCH] ?: true,
        lastWatchedFolderUri = this[Keys.LAST_WATCHED_FOLDER_URI],
        sortMode = runCatching {
            SortMode.valueOf(this[Keys.SORT_MODE] ?: SortMode.NAME.name)
        }.getOrDefault(SortMode.NAME),
        themeMode = runCatching {
            ThemeMode.valueOf(this[Keys.THEME_MODE] ?: ThemeMode.DARK.name)
        }.getOrDefault(ThemeMode.DARK),
        watchSubfolders = this[Keys.WATCH_SUBFOLDERS] ?: false,
        keepScreenAwake = this[Keys.KEEP_SCREEN_AWAKE] ?: true
    )
}
