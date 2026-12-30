package me.danprav.liveboard.ui.state

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.flow.StateFlow
import me.danprav.liveboard.LiveBoardApp

class LiveBoardViewModel(application: Application) : AndroidViewModel(application) {
    private val app = application as LiveBoardApp

    val controller = MainController(
        source = app.boardSource,
        settingsStore = app.settingsStore,
        scope = viewModelScope,
        imageLoader = app.boardImageLoader
    )

    val uiState: StateFlow<MainUiState> = controller.uiState

    override fun onCleared() {
        controller.dispose()
        super.onCleared()
    }
}
