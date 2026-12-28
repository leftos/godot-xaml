@tool
extends Texture2D

# Sets an Engine meta from each method a draw of this texture calls, so the editor checks see
# whether a preview ran any of them.


func _get_width() -> int:
	Engine.set_meta("gx_e23_size", true)
	return 16


func _get_height() -> int:
	Engine.set_meta("gx_e23_size", true)
	return 16


func _draw_rect(_to: RID, _rect: Rect2, _tile: bool, _modulate: Color, _transpose: bool) -> void:
	Engine.set_meta("gx_e23_draw", true)
