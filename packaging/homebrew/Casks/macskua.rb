# © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.

cask "macskua" do
  arch arm: "arm64", intel: "x64"

  version "2.4.0"
  sha256 :no_check

  url "https://github.com/WStratos1101/MacSkua/releases/download/v#{version}/MacSkua-#{version}-macos-#{arch}.dmg"
  name "MacSkua"
  desc "Native macOS AQW automation client with Metal Ruffle and SKADI Assistant"
  homepage "https://github.com/WStratos1101/MacSkua"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on macos: :ventura

  app "MacSkua.app"

  postflight do
    system_command "/usr/bin/xattr",
                   args: ["-cr", "#{appdir}/MacSkua.app"],
                   sudo: false
  end

  zap trash: [
    "~/Library/Application Support/MacSkua",
    "~/Library/Application Support/MacSkuaPlayer",
  ]
end
