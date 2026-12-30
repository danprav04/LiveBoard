package me.danprav.liveboard

import android.app.Application
import coil3.ImageLoader
import coil3.SingletonImageLoader
import me.danprav.liveboard.core.image.BoardImageLoader
import me.danprav.liveboard.core.settings.DataStoreSettingsStore
import me.danprav.liveboard.core.source.SafBoardSource

class LiveBoardApp : Application(), SingletonImageLoader.Factory {
    lateinit var boardSource: SafBoardSource
        private set
    lateinit var settingsStore: DataStoreSettingsStore
        private set
    lateinit var boardImageLoader: BoardImageLoader
        private set

    override fun onCreate() {
        super.onCreate()
        boardSource = SafBoardSource(this)
        settingsStore = DataStoreSettingsStore(this)
        boardImageLoader = BoardImageLoader(boardSource)
    }

    override fun newImageLoader(context: android.content.Context): ImageLoader =
        BoardImageLoader.buildThumbnailImageLoader(context)
}
