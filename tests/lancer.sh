#!/bin/sh
# Compile les scripts avec le vrai moteur (Breen), puis lance les tests : banque seule, puis les scripts de l'inventaire chargés avec elle.
# SBOX_ENGINE : dossier de s&box (Steam). DXRP_DLL : package.dxura.rp.dll. FILTRE=T41 pour choisir, PILE=1 pour les détails.
cd "$(dirname "$0")/banc" || exit 1
: "${SBOX_ENGINE:=D:/SteamLibrary/steamapps/common/sbox}"
: "${DXRP_DLL:=../../../union-sbox-inventory/.sbox/bin/package.dxura.rp.dll}"
DXRP_DLL=$(realpath "$DXRP_DLL"); command -v cygpath >/dev/null && DXRP_DLL=$(cygpath -m "$DXRP_DLL")
export SBOX_ENGINE DXRP_DLL
dotnet build -v q --nologo || exit 1
dotnet bin/Debug/net11.0/Sandbox.Test.Engine.dll ../../Assets/scripts ../scripts || exit 1
echo "--- avec les scripts de l'inventaire"
dotnet bin/Debug/net11.0/Sandbox.Test.Engine.dll ../../Assets/scripts ../scripts ../scripts_inventaire ../../../union-sbox-inventory/csx/Assets/scripts
