workspace {
    id = "6ae115ba87040d459b6ccf40"
    engine = ~docker
    ignores = [ "**/bin" "**/obj" "**/node_modules" "**/TestResults"
                "**/.fscript" ".out" ".terrabuild" ]
}

variable config { default = "Release" }
variable version { default = "0.0.0" }

locals {
    versions = {
        dotnet_sdk: "11.0.100"
        node: "24"
        terrabuild: "latest"
    }
}

target build {
    artifacts = ~managed
    depends_on = [ target.^build ]
}

target test {
    artifacts = ~managed
    depends_on = [ target.build ]
}

extension @dotnet {
    image = "mcr.microsoft.com/dotnet/sdk:${local.versions.dotnet_sdk}"
    platform = "linux/${terrabuild.arch}"
    defaults { configuration = var.config }
    env {
        MSBUILDDISABLENODEREUSE = "1"
        DOTNET_CLI_USE_MSBUILD_SERVER = "0"
        UseSharedCompilation = "false"
    }
}
