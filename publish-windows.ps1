$root = Split-Path -Parent $MyInvocation.MyCommand.Path

dotnet publish "$root\InspectionServer" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "$root\release\InspectionServer"
dotnet publish "$root\InspectionAgent" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "$root\release\InspectionAgent"
dotnet publish "$root\InspectionControlPanel" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "$root\release\InspectionControlPanel"
