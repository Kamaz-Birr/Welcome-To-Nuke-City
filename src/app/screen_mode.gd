extends Node
## Autoload "ScreenMode": Alt+Enter switches between exclusive fullscreen
## (what the game starts in, at the monitor's own resolution) and a window.
##
## The first time, the window opens at the largest standard 16:9 size that
## fits comfortably on the screen (2560x1440 on a 4K monitor), centred. If
## you move or resize it, going fullscreen and back puts it where you left it.

signal changed(fullscreen: bool)

const WINDOW_SIZES: Array[Vector2i] = [
	Vector2i(2560, 1440), Vector2i(1920, 1080), Vector2i(1600, 900), Vector2i(1280, 720),
]
## Room kept free for the title bar and borders when picking a size.
const FRAME_ALLOWANCE := Vector2i(32, 96)

var _last_window := Rect2i()   ## where the window was; empty until it has been one


func _ready() -> void:
	process_mode = Node.PROCESS_MODE_ALWAYS


func _input(event: InputEvent) -> void:
	if event.is_action_pressed(&"toggle_fullscreen") and not event.is_echo():
		get_viewport().set_input_as_handled()
		toggle()


func is_fullscreen() -> bool:
	var mode := get_window().mode
	return mode == Window.MODE_EXCLUSIVE_FULLSCREEN or mode == Window.MODE_FULLSCREEN


func toggle() -> void:
	if is_fullscreen():
		go_windowed()
	else:
		go_fullscreen()


func go_fullscreen() -> void:
	var win := get_window()
	if not is_fullscreen():
		_last_window = Rect2i(win.position, win.size)
	win.mode = Window.MODE_EXCLUSIVE_FULLSCREEN
	changed.emit(true)


## Leave size at zero to get the last window back (or a size that fits, the
## first time); pass one to open a window of exactly that size, centred.
func go_windowed(size := Vector2i.ZERO) -> void:
	var win := get_window()
	win.mode = Window.MODE_WINDOWED
	if size != Vector2i.ZERO:
		win.size = size
		win.move_to_center()
	elif _last_window.has_area():
		win.size = _last_window.size
		win.position = _last_window.position
	else:
		win.size = _fitting_size(win.current_screen)
		win.move_to_center()
	changed.emit(false)


func _fitting_size(screen: int) -> Vector2i:
	var room := DisplayServer.screen_get_usable_rect(screen).size - FRAME_ALLOWANCE
	for candidate in WINDOW_SIZES:
		if candidate.x <= room.x and candidate.y <= room.y:
			return candidate
	return WINDOW_SIZES[-1]
