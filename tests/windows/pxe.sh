#!/usr/bin/env bash
# The network of the network boot test, on a throwaway Ubuntu of GitHub Actions: MatHub as it is delivered (its image, docker-compose.yml), a DHCP server set up as MatHub's
# page "Setting up" says, a share with the files of Windows, and a wire (br-lab) for the virtual computers.   pxe.sh windows|linux <folder with space>
set -euo pipefail
[ "${GITHUB_ACTIONS:-}" = true ] || { echo 'Only on a throwaway machine of GitHub Actions.'; exit 64; }
part=$1 vm=$2
cd "$(dirname "$0")/../.."

(sudo apt-get update -qq && sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq --no-install-recommends \
  qemu-system-x86 qemu-utils ovmf ipxe-qemu dnsmasq-base samba p7zip-full wimtools libwin-hivex-perl) > /tmp/apt.log 2>&1 & apt=$!
docker build -q -t ghcr.io/real-ttx/mathub:latest . > /tmp/image.log 2>&1 & image=$!
(cd tests/windows && npm install --no-audit --no-fund && npx playwright-core install chromium-headless-shell) > /tmp/npm.log 2>&1 & npm=$!
if [ "$part" = windows ]; then
  # Windows 11 Enterprise, evaluation, 64 bit, English (microsoft.com/evalcenter): for this run only, never keep or upload it
  curl -fsSL --retry 5 --retry-all-errors -w '%{url_effective} %{size_download} bytes in %{time_total} s\n' -o "$vm/windows.iso" 'https://go.microsoft.com/fwlink/?linkid=2334167&clcid=0x409&culture=en-us&country=us' & files=$!
else
  # the network installer of Debian 13
  (for f in linux initrd.gz; do curl -fsSL --retry 5 --retry-all-errors -o "$vm/$f" "https://deb.debian.org/debian/dists/trixie/main/installer-amd64/current/images/netboot/debian-installer/amd64/$f"; done) & files=$!
fi
wait $apt || { tail -30 /tmp/apt.log; exit 1; }
wait $npm || { tail -30 /tmp/npm.log; exit 1; }
wait $files

# the wire: 10.77.0.1 is this machine, the computers reach the internet through it
sudo ip link add br-lab type bridge
sudo ip addr add 10.77.0.1/24 dev br-lab
sudo ip link set br-lab up
for tap in tap0 tap1; do sudo ip tuntap add "$tap" mode tap user "$USER"; sudo ip link set "$tap" master br-lab up; done
sudo sysctl -qw net.ipv4.ip_forward=1
sudo iptables -t nat -A POSTROUTING -s 10.77.0.0/24 ! -o br-lab -j MASQUERADE
sudo iptables -I DOCKER-USER -i br-lab -j ACCEPT
sudo iptables -I DOCKER-USER -o br-lab -j ACCEPT

# DHCP: the four lines of MatHub's page "Setting up"
cat > /tmp/dnsmasq.conf <<'CONF'
interface=br-lab
bind-interfaces
except-interface=lo
dhcp-range=10.77.0.100,10.77.0.200,2h
dhcp-leasefile=/tmp/dnsmasq.leases
log-dhcp
log-facility=/tmp/dnsmasq.log
dhcp-match=set:efi-x86_64,option:client-arch,7
dhcp-match=set:efi-x86_64,option:client-arch,9
dhcp-boot=tag:efi-x86_64,ipxe.efi,,10.77.0.1
dhcp-boot=tag:!efi-x86_64,undionly.kpxe,,10.77.0.1
CONF
sudo dnsmasq -C /tmp/dnsmasq.conf

if [ "$part" = windows ]; then
  # the share with the contents of the ISO, read only, with an account of its own
  7z x -y -bso0 -bsp0 -o"$vm/media" "$vm/windows.iso"; rm "$vm/windows.iso"
  find "$vm/media" -maxdepth 1 | head -20
  sudo useradd -M -s /usr/sbin/nologin deploy
  printf 'Start12345\nStart12345\n' | sudo smbpasswd -a -s deploy
  printf '[global]\nserver role = standalone server\nmap to guest = never\nlog level = 1\n[win11]\npath = %s\nread only = yes\nvalid users = deploy\nacl allow execute always = yes\nforce user = %s\n' "$vm/media" "$USER" | sudo tee /etc/samba/smb.conf
  sudo smbd -D
  # what somebody uploads as the boot image. The virtual computer has no TPM and no Secure Boot: LabConfig, the switch of the setup for test machines, goes into Windows PE
  mkdir -p "$vm/image" "$vm/hive"
  cp "$(find "$vm/media/boot" -iname bcd)" "$vm/image/BCD"; cp "$(find "$vm/media/boot" -iname boot.sdi)" "$vm/image/boot.sdi"; cp "$vm/media/sources/boot.wim" "$vm/image/boot.wim"
  chmod u+w "$vm"/image/*
  wimlib-imagex extract "$vm/image/boot.wim" 2 /Windows/System32/config/SYSTEM --dest-dir="$vm/hive" --no-acls > /dev/null
  printf 'Windows Registry Editor Version 5.00\n\n[HKEY_LOCAL_MACHINE\\SYSTEM\\Setup\\LabConfig]\n"BypassTPMCheck"=dword:00000001\n"BypassSecureBootCheck"=dword:00000001\n' > /tmp/lab.reg
  hivexregedit --merge --prefix 'HKEY_LOCAL_MACHINE\SYSTEM' "$vm/hive/SYSTEM" /tmp/lab.reg
  wimlib-imagex update "$vm/image/boot.wim" 2 --command="add '$vm/hive/SYSTEM' /Windows/System32/config/SYSTEM" > /dev/null
  ls -l "$vm/image"
fi

wait $image || { tail -60 /tmp/image.log; exit 1; }
docker compose up -d --wait --pull missing
docker compose exec -T web ls -l /app/netboot
