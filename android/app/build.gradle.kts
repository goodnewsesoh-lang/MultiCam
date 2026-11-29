plugins {
    id("com.android.application")
}

android {
    namespace = "com.multicam.camera"
    compileSdk = 34

    defaultConfig {
        applicationId = "com.multicam.camera"
        minSdk = 21
        targetSdk = 34
        versionCode = System.getenv("VERSION_CODE")?.toIntOrNull() ?: 1
        versionName = "1.0"
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}
