import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

val localProps = Properties().apply {
    rootProject.file("local.properties").takeIf { it.exists() }?.inputStream()?.use { load(it) }
}

val filterPack = rootProject.file("../filters/out/pack")
val copyFilters = tasks.register<Copy>("copyFilters") {
    doFirst {
        if (!filterPack.isDirectory) {
            throw GradleException(
                "Pacote de filtros ausente em ${filterPack.absolutePath}. " +
                    "Rode scripts/build-pc.ps1 ou node src/compile.mjs antes de compilar o Android."
            )
        }
    }
    from(filterPack)
    into(layout.projectDirectory.dir("src/main/assets/filters"))
}

android {
    namespace = "com.velarlabs.velarbrowser"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.velarlabs.velarbrowser"
        minSdk = 26
        targetSdk = 35
        versionCode = 8
        versionName = "1.1.7"
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    signingConfigs {
        create("release") {
            val store = localProps.getProperty("velar.keystore")
            if (!store.isNullOrBlank()) {
                storeFile = file(store)
                storePassword = localProps.getProperty("velar.storePassword")
                keyAlias = localProps.getProperty("velar.keyAlias", "ntplayone")
                keyPassword = localProps.getProperty("velar.keyPassword", storePassword)
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            isShrinkResources = false
            signingConfig = signingConfigs.getByName("release")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_21
        targetCompatibility = JavaVersion.VERSION_21
    }

    kotlinOptions {
        jvmTarget = "21"
    }

    buildFeatures {
        buildConfig = true
    }

    packaging {
        resources.excludes += setOf("META-INF/LICENSE*", "META-INF/NOTICE*")
    }
}

dependencies {
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("androidx.webkit:webkit:1.12.1")
    testImplementation("junit:junit:4.13.2")
}

tasks.named("preBuild") { dependsOn(copyFilters) }
