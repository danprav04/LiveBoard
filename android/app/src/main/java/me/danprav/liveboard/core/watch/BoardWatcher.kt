package me.danprav.liveboard.core.watch

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import me.danprav.liveboard.core.model.FolderSnapshot
import me.danprav.liveboard.core.model.FolderSnapshotKind
import me.danprav.liveboard.core.model.ImageEntry
import me.danprav.liveboard.core.model.SortMode
import me.danprav.liveboard.core.sort.NaturalComparator
import me.danprav.liveboard.core.source.BoardSource

/**
 * Hybrid foreground folder watcher pairing ContentObserver wake-ups with adaptive polling.
 * Uses max(baseIntervalMs, lastScanMs * 3) to keep battery and SAF latency healthy on large trees.
 */
class BoardWatcher(
    private val source: BoardSource,
    private val scope: CoroutineScope,
    private val baseIntervalMs: Long = 2_000L,
    private val coalesceDelayMs: Long = 40L
) {
    private val _snapshots = MutableSharedFlow<FolderSnapshot>(extraBufferCapacity = 16)
    val snapshots: SharedFlow<FolderSnapshot> = _snapshots.asSharedFlow()

    private val stateLock = Any()
    private val scanMutex = Mutex()
    private val wakeChannel = Channel<Unit>(Channel.CONFLATED)

    private var sessionJob: Job? = null
    private var observerJob: Job? = null
    private var sessionId: Long = 0L

    private var rootFolderUri: String? = null
    private var rootFolderId: String? = null
    private var watchSubfolders: Boolean = false
    private var sortMode: SortMode = SortMode.NAME
    private var hasInitialScan: Boolean = false
    private var knownItems: Map<String, ImageEntry> = emptyMap()
    private var isPaused: Boolean = false

    fun startWatching(
        folderUri: String,
        watchSubfolders: Boolean,
        sortMode: SortMode
    ) {
        stopWatching()

        val mySession: Long
        synchronized(stateLock) {
            sessionId++
            mySession = sessionId
            this.rootFolderUri = folderUri
            this.rootFolderId = folderUri
            this.watchSubfolders = watchSubfolders
            this.sortMode = sortMode
            this.hasInitialScan = false
            this.knownItems = emptyMap()
        }

        observerJob = scope.launch {
            try {
                source.observeChanges(folderUri).collect {
                    if (isCurrentSession(mySession)) {
                        wakeChannel.trySend(Unit)
                    }
                }
            } catch (_: CancellationException) {
                // Normal shutdown.
            }
        }

        sessionJob = scope.launch {
            runLoop(mySession, folderUri, watchSubfolders)
        }
    }

    fun stopWatching() {
        val prevSession: Job?
        val prevObserver: Job?
        synchronized(stateLock) {
            sessionId++
            prevSession = sessionJob
            prevObserver = observerJob
            sessionJob = null
            observerJob = null
            rootFolderUri = null
            rootFolderId = null
            hasInitialScan = false
            knownItems = emptyMap()
        }
        prevObserver?.cancel()
        prevSession?.cancel()
    }

    fun setPaused(paused: Boolean) {
        val shouldWake: Boolean
        synchronized(stateLock) {
            shouldWake = isPaused && !paused && rootFolderUri != null
            isPaused = paused
        }
        if (shouldWake) {
            requestImmediateScan()
        }
    }

    fun updateSortMode(newMode: SortMode) {
        val snapshot: FolderSnapshot?
        synchronized(stateLock) {
            if (sortMode == newMode) return
            sortMode = newMode
            val rootUri = rootFolderUri
            val rootId = rootFolderId
            if (rootUri != null && rootId != null && hasInitialScan) {
                val sorted = knownItems.values.sortedWith(NaturalComparator.forImages(newMode))
                snapshot = FolderSnapshot(
                    kind = FolderSnapshotKind.UPDATE,
                    rootFolderId = rootId,
                    rootFolderUri = rootUri,
                    items = sorted,
                    added = emptyList(),
                    modified = emptyList(),
                    deletedIds = emptyList(),
                    renamedIds = emptyMap()
                )
            } else {
                snapshot = null
            }
        }
        if (snapshot != null) {
            _snapshots.tryEmit(snapshot)
        }
    }

    fun requestImmediateScan() {
        wakeChannel.trySend(Unit)
    }

    private suspend fun runLoop(mySession: Long, folderUri: String, watchSubfolders: Boolean) {
        // Run initial baseline scan immediately unless paused.
        var paused = synchronized(stateLock) { isPaused }
        if (!paused) {
            reconcile(mySession, folderUri, watchSubfolders)
        }

        var nextWaitMs = baseIntervalMs
        while (isCurrentSession(mySession)) {
            val signaled = withTimeoutOrNull(nextWaitMs) {
                wakeChannel.receive()
                true
            } ?: false

            if (!isCurrentSession(mySession)) break

            paused = synchronized(stateLock) { isPaused }
            if (paused) {
                nextWaitMs = baseIntervalMs
                continue
            }

            if (signaled && coalesceDelayMs > 0L) {
                delay(coalesceDelayMs)
                while (wakeChannel.tryReceive().isSuccess) {
                    // Coalesce burst notifications.
                }
            }

            val elapsedMs = reconcile(mySession, folderUri, watchSubfolders)
            nextWaitMs = maxOf(baseIntervalMs, elapsedMs * 3L).coerceAtMost(30_000L)
        }
    }

    private suspend fun reconcile(
        mySession: Long,
        folderUri: String,
        watchSubfolders: Boolean
    ): Long = scanMutex.withLock {
        if (!isCurrentSession(mySession)) return@withLock 0L

        val startMs = System.currentTimeMillis()
        val scanned = try {
            source.scanImages(folderUri, watchSubfolders)
        } catch (ce: CancellationException) {
            throw ce
        } catch (_: Exception) {
            return@withLock (System.currentTimeMillis() - startMs).coerceAtLeast(0L)
        }
        val elapsedMs = (System.currentTimeMillis() - startMs).coerceAtLeast(0L)

        val discovered = LinkedHashMap<String, ImageEntry>(scanned.size)
        for (item in scanned) {
            discovered[item.id] = item
        }

        val snapshot: FolderSnapshot?
        synchronized(stateLock) {
            if (sessionId != mySession) return@withLock elapsedMs

            val added = ArrayList<ImageEntry>()
            val modified = ArrayList<ImageEntry>()
            val deletedIds = ArrayList<String>()

            for ((id, item) in discovered) {
                val previous = knownItems[id]
                if (previous == null) {
                    added.add(item)
                } else if (!previous.hasSameStamp(item)) {
                    modified.add(item)
                }
            }

            for (oldId in knownItems.keys) {
                if (oldId !in discovered) {
                    deletedIds.add(oldId)
                }
            }

            val isInitial = !hasInitialScan
            val hasChanges = added.isNotEmpty() || modified.isNotEmpty() || deletedIds.isNotEmpty()
            if (isInitial || hasChanges) {
                val comparator = NaturalComparator.forImages(sortMode)
                val sortedAll = discovered.values.sortedWith(comparator)
                added.sortWith(comparator)
                modified.sortWith(comparator)

                knownItems = discovered
                hasInitialScan = true

                snapshot = FolderSnapshot(
                    kind = if (isInitial) FolderSnapshotKind.INITIAL else FolderSnapshotKind.UPDATE,
                    rootFolderId = rootFolderId ?: folderUri,
                    rootFolderUri = folderUri,
                    items = sortedAll,
                    added = if (isInitial) emptyList() else added,
                    modified = if (isInitial) emptyList() else modified,
                    deletedIds = if (isInitial) emptyList() else deletedIds,
                    renamedIds = emptyMap()
                )
            } else {
                snapshot = null
            }
        }

        if (snapshot != null && isCurrentSession(mySession)) {
            _snapshots.tryEmit(snapshot)
        }
        elapsedMs
    }

    private fun isCurrentSession(mySession: Long): Boolean =
        synchronized(stateLock) { sessionId == mySession }
}
