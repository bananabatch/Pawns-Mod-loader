# A small window to drag a file from: python3 drag.py <file>
import sys, gi
gi.require_version("Gtk", "4.0")
from gi.repository import Gdk, Gio, GLib, GObject, Gtk
def start(app):
    label = Gtk.Label(label="Drag me")
    source = Gtk.DragSource()
    uri = (Gio.File.new_for_path(sys.argv[1]).get_uri() + "\r\n").encode()
    source.connect("prepare", lambda *a: Gdk.ContentProvider.new_for_bytes("text/uri-list", GLib.Bytes.new(uri)))
    label.add_controller(source)
    window = Gtk.ApplicationWindow(application=app, title="Drag source", child=label, default_width=200, default_height=120)
    window.present()
app = Gtk.Application(application_id="test.drag", flags=Gio.ApplicationFlags.NON_UNIQUE)
app.connect("activate", start)
app.run([])
