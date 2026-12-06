package com.sweetpotato.manager

import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.unit.DpSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Window
import androidx.compose.ui.window.WindowPosition
import androidx.compose.ui.window.application
import androidx.compose.ui.window.rememberWindowState
import top.lsfstudio.spcupdater.UpdaterInfo

fun main(args: Array<String>) {
    if (args.any { it == "--version" }) {
        println(UpdaterInfo.VERSION)
        return
    }
    application {
        val windowState = rememberWindowState(
            size = DpSize(1180.dp, 800.dp),
            position = WindowPosition.Aligned(Alignment.Center),
        )
        val explicitClient = remember {
            args.firstOrNull { it.startsWith("--client=") }?.substringAfter("--client=")
        }

        Window(
            onCloseRequest = ::exitApplication,
            title = "SweetPotatoClient Manager",
            state = windowState,
        ) {
            ManagerApp(
                explicitClient = explicitClient,
                onExit = ::exitApplication,
            )
        }
    }
}
