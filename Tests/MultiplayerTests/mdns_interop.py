"""Findet einen laufenden ChessMaster-LAN-Host mit der unabhaengigen Bibliothek "zeroconf"."""
import sys, time
from zeroconf import Zeroconf, ServiceBrowser, IPVersion
found = []
class L:
    def add_service(self, z, t, n):
        i = z.get_service_info(t, n, 3000)
        if i: found.append((n, i.parsed_addresses(IPVersion.V4Only), i.port, {k.decode(): v.decode() for k, v in i.properties.items()}))
    def update_service(self, *a): pass
    def remove_service(self, *a): pass
z = Zeroconf(ip_version=IPVersion.V4Only); ServiceBrowser(z, "_chessmaster._tcp.local.", L()); time.sleep(5); z.close()
print("ZEROCONF", found); sys.exit(0 if found else 1)
