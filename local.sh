if [ ! -f env.local ]; then
    echo "Looks like env.local doesn't exist. Creating... "
    echo "Please set env.local properties."
    
    cat > env.local <<- EOF
CONFIGURATION=Release
JELLYFIN_TARGET=jf12 # jf11 for Jellyfin 10.11, jf12 for Jellyfin 12
REMOTE=false # if true we will send files over via scp
# USER= Set the user name to connect to HOST
# HOST= Host for jellyfin remote server
PLUGIN_PATH=
EOF
    exit 1
fi;

source env.local

if [ -z "$REMOTE" ]; then
  echo "Setting REMOTE in env.local is a requirement."
  exit 1
else
  if [[ "$REMOTE" =~ ^(true|false)$ ]]; then
    if [[ "$REMOTE" =~ ^true$ ]]; then
        if [ -z "$USER" ] || [ -z "$HOST" ]; then
          echo "You must set USER & HOST in env.local if using remote!"
          exit 1
        fi;
    fi;
  else
    echo "REMOTE in env.local must be a boolean!"
    exit 1
  fi;
fi;

if [ -z "$PLUGIN_PATH" ]; then
  echo "Setting PLUGIN_PATH in env.local is a requirement."
  exit 1
fi;

PLUGIN_VERSION=$(grep '<FileVersion>' < Jellyfin.Plugin.Streamyfin/Jellyfin.Plugin.Streamyfin.csproj | sed 's/.*<FileVersion>\(.*\)<\/FileVersion>/\1/')
echo "Current version: $PLUGIN_VERSION"

TARGET=${JELLYFIN_TARGET:-jf12}
dotnet build Jellyfin.Plugin.Streamyfin --configuration $CONFIGURATION -p:JellyfinTarget=$TARGET || exit 1
BUILT=Jellyfin.Plugin.Streamyfin/bin/$CONFIGURATION/$(dotnet msbuild Jellyfin.Plugin.Streamyfin -getProperty:TargetFramework -p:JellyfinTarget=$TARGET -nologo)

rm -rf ./dist/
mkdir ./dist/

# The plugin, the libraries it ships and the translations' folders, as in the zip.
cp $BUILT/*.dll ./dist/
find $BUILT -mindepth 1 -type d -exec cp -R {} ./dist/ \;

if [ "$REMOTE" = "true" ]; then
  scp -r ./dist/* $USER@$HOST:$PLUGIN_PATH/Streamyfin_$PLUGIN_VERSION
else
  # What dist holds, not dist itself: GNU cp puts a folder inside one that is already there.
  mkdir -p $PLUGIN_PATH/Streamyfin_$PLUGIN_VERSION
  cp -R ./dist/. $PLUGIN_PATH/Streamyfin_$PLUGIN_VERSION
fi;
