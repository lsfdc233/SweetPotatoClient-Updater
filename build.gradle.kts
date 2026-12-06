import org.jetbrains.compose.desktop.application.dsl.TargetFormat
import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    kotlin("jvm") version "2.5.0"
    id("org.jetbrains.kotlin.plugin.compose") version "2.5.0"
    id("org.jetbrains.compose") version "1.13.0"
    id("com.gradleup.shadow") version "9.0.0"
}

group = "com.sweetpotato"
version = "0.1.0"

val versionText = layout.projectDirectory.file("src/main/resources/version.txt").asFile.readText().trim()

kotlin {
    jvmToolchain(21)
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_21)
    }
}

dependencies {
    implementation(compose.desktop.currentOs)
    implementation("top.yukonga.miuix.kmp:miuix-ui-desktop:0.9.4")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-swing:1.10.2")
}

compose.desktop {
    application {
        mainClass = "com.sweetpotato.manager.MainKt"

        nativeDistributions {
            targetFormats(TargetFormat.Exe, TargetFormat.Msi)
            packageName = "SweetPotatoClientManager"
            packageVersion = "0.1.0"
            description = "SweetPotatoClient Manager - Compose Desktop + Miuix prototype"
            vendor = "SweetPotatoClient"
        }
    }
}

tasks.withType<JavaCompile>().configureEach {
    options.release.set(21)
}

// Fail fast if the build JVM is not JDK 21 (the prototype must not depend on the
// client's bundled jlink runtime).
tasks.register("verifyJdk21") {
    val javaVersion = JavaVersion.current()
    doLast {
        check(javaVersion.isCompatibleWith(JavaVersion.VERSION_21)) {
            "This prototype must be built with JDK 21, but Gradle is running on $javaVersion (${System.getProperty("java.home")})."
        }
        println("verifyJdk21: OK - ${System.getProperty("java.version")} at ${System.getProperty("java.home")}")
    }
}

tasks.named("build") {
    dependsOn("verifyJdk21")
}

// ---------------------------------------------------------------------------
// Native Manager packaging
// ---------------------------------------------------------------------------

tasks.shadowJar {
    archiveFileName.set("update.jar")
    mergeServiceFiles()
    manifest {
        attributes(
            "Main-Class" to "com.sweetpotato.manager.MainKt",
            "Implementation-Title" to "SweetPotatoClient-Manager",
            "Implementation-Version" to versionText,
        )
    }
    exclude("META-INF/*.SF", "META-INF/*.DSA", "META-INF/*.RSA")
}

val jlinkExecutable: String = run {
    val candidate = File(System.getProperty("java.home"), "bin/jlink.exe")
    if (candidate.isFile) candidate.absolutePath else "jlink"
}
val embeddedRuntimeDir = layout.buildDirectory.dir("runtime")

tasks.register<Exec>("embeddedRuntime") {
    group = "distribution"
    description = "jlink runtime for Compose Desktop"
    val out = embeddedRuntimeDir.get().asFile
    outputs.dir(out)
    doFirst {
        delete(out)
        out.parentFile.mkdirs()
    }
    commandLine(
        jlinkExecutable,
        "--add-modules",
        "java.base,java.net.http,java.logging,java.desktop,java.naming,java.management,java.xml,jdk.crypto.ec,jdk.charsets,jdk.unsupported,jdk.zipfs",
        "--strip-debug", "--no-header-files", "--no-man-pages", "--compress=zip-6",
        "--output", out.absolutePath,
    )
}

tasks.register<Zip>("runtimeZip") {
    group = "distribution"
    dependsOn("embeddedRuntime")
    from(embeddedRuntimeDir)
    archiveFileName.set("runtime.zip")
    destinationDirectory.set(layout.buildDirectory.dir("runtime-zip"))
}

val cscExecutable: String = run {
    val windir = System.getenv("WINDIR") ?: "C:\\Windows"
    listOf("Framework64", "Framework")
        .map { File("$windir\\Microsoft.NET\\$it\\v4.0.30319\\csc.exe") }
        .firstOrNull { it.isFile }?.absolutePath ?: "csc"
}

val minGitZip = layout.projectDirectory.file("launcher/MinGit-64-bit.zip").asFile
val shadowJarFile = layout.buildDirectory.file("libs/update.jar").get().asFile
val runtimeZipFile = layout.buildDirectory.file("runtime-zip/runtime.zip").get().asFile
val launcherSource = layout.projectDirectory.file("launcher/UpdateLauncher.cs").asFile
val clientRoot = layout.projectDirectory.dir("..")
val outputExe = clientRoot.file("SweetPotatoClient-Manager.exe").asFile
val releaseCopy = layout.projectDirectory.dir("dist").file("SweetPotatoClient-Manager-$versionText.exe").asFile

tasks.register<Exec>("buildExe") {
    group = "distribution"
    description = "Build single-file SweetPotatoClient-Manager.exe"
    dependsOn(tasks.shadowJar, "runtimeZip")
    inputs.file(shadowJarFile)
    inputs.file(runtimeZipFile)
    inputs.file(minGitZip)
    inputs.file(launcherSource)
    outputs.file(outputExe)
    outputs.file(releaseCopy)

    doFirst {
        outputExe.parentFile.mkdirs()
        if (outputExe.exists()) {
            var waited = 0
            while (outputExe.exists() && waited < 10000) {
                if (outputExe.delete()) break
                Thread.sleep(200)
                waited += 200
            }
            if (outputExe.exists()) {
                throw GradleException("无法覆盖 ${outputExe.absolutePath}：请关闭正在运行的 SweetPotatoClient-Manager.exe")
            }
        }
        logger.lifecycle("生成本地 Manager：${outputExe.absolutePath}")
    }

    doLast {
        releaseCopy.parentFile.mkdirs()
        outputExe.copyTo(releaseCopy, overwrite = true)
        logger.lifecycle("Manager Release：${releaseCopy.absolutePath}")
    }

    commandLine(
        cscExecutable,
        "/nologo",
        "/target:exe",
        "/platform:anycpu",
        "/optimize+",
        "/out:${outputExe.absolutePath}",
        "/resource:${shadowJarFile.absolutePath},update.jar",
        "/resource:${runtimeZipFile.absolutePath},runtime.zip",
        "/resource:${minGitZip.absolutePath},mingit.zip",
        "/reference:System.IO.Compression.dll",
        "/reference:System.IO.Compression.FileSystem.dll",
        launcherSource.absolutePath,
    )
}

tasks.register("dist") {
    group = "distribution"
    description = "Package the native Manager exe"
    dependsOn("buildExe")
}

