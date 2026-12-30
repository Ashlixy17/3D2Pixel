//在低分辨率视口里逐格判断边线, 使用 Forward+ 的反向深度
shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, depth_test_disabled, shadows_disabled;

uniform sampler2D scene_tex : hint_screen_texture, repeat_disable, filter_nearest; //原画面的颜色纹理
uniform sampler2D depth_tex : hint_depth_texture, repeat_disable, filter_nearest; //记录每个像素远近的深度纹理
uniform sampler2D normal_tex : hint_normal_roughness_texture, repeat_disable, filter_nearest; //从前三个通道读取表面朝向的法线纹理

//选择基础画面, 外描边, 组合效果或两种调试遮罩
uniform int mode : hint_enum("Base", "Outer", "Combined", "Depth mask", "Inner mask") = 2;
uniform bool editor_world_band = false; //编辑器能转动镜头, 开启后用世界坐标判断角色层
uniform bool layer_enabled = false; //是否按角色所在的深度范围分层
uniform bool actor_only = true; //分层时是否只处理角色所在的那一层
uniform bool outline_enabled = true; //是否把外描边颜色混入画面
uniform bool toon = false; //是否把白模的明暗分成四档

uniform float actor_z = 0.0; //角色层中心的世界 Z 坐标
uniform float layer_half_width : hint_range(0.01, 100.0, 0.01) = 0.98; //角色层前后各自的厚度
uniform float depth_threshold : hint_range(0.01, 1.0, 0.005) = 0.155; //识别前后物体边界需要的最小深度差
uniform float normal_threshold : hint_range(0.01, 2.0, 0.01) = 0.68; //判断表面转折是否明显的门槛
uniform float shadow : hint_range(0.0, 1.0) = 0.945; //外描边颜色的混合比例
uniform float highlight : hint_range(0.0, 1.0) = 0.20; //内棱增加的亮度
uniform vec3 ink : source_color = vec3(0.095, 0.124, 0.24); //外描边的颜色
uniform vec3 bias = vec3(0.55, 1.0, 0.7); //选择从哪个方向给转折处加亮的权重

uniform int outline_width : hint_range(1, 4) = 1; //向轮廓外查找的格数
uniform bool diagonal = false; //是否补上四个斜角
uniform vec3 rim_color : source_color = vec3(1.0); //内棱的提亮颜色

uniform vec3 darkest : source_color; //最暗一档的颜色
uniform vec3 shade : source_color; //背光档颜色
uniform vec3 midtone : source_color; //受光档颜色
uniform vec3 brightest : source_color; //最亮一档的颜色
uniform float dark_cutoff = 0.12; //保护深色材质的亮度上限
uniform vec3 light_direction = vec3(0.6, 0.78, 0.36); //分色光的方向
uniform float light_weight = 0.62; //表面朝向对分色的影响
uniform float shade_break = 0.03; //背光档起点
uniform float mid_break = 0.36; //受光档起点
uniform float bright_break = 0.68; //最亮档起点

uniform float brightness = 1.0; //亮度倍率
uniform float saturation = 1.0; //保留原色的程度
uniform float contrast = 1.0; //围绕中灰调整明暗差
uniform bool posterize = false; //是否减少颜色档数
uniform int levels = 8; //每个颜色通道保留的档数
uniform int dither_mode = 1; //0 关闭, 1 有序抖动, 2 固定噪点
uniform float dither_strength = 0.5; //相邻色阶之间的扰动强度

//根据低分辨率像素位置 cell 计算抖动, 不使用时间以免静止时闪烁
float dither_at(vec2 cell) {
	if (dither_mode == 0) { return 0.0; }
	if (dither_mode == 2) {
		return fract(52.982 * fract(dot(cell, vec2(0.06711, 0.00584)))) - 0.5;
	}
	const int bayer[16] = {0,8,2,10, 12,4,14,6, 3,11,1,9, 15,7,13,5}; //4x4 网格中各格的亮度顺序
	ivec2 tile = ivec2(mod(cell, 4.0)); //当前像素在网格中的位置
	return (float(bayer[tile.y * 4 + tile.x]) + 0.5) / 16.0 - 0.5;
}

//调整颜色 rgb, 用当前像素位置 cell 给色阶过渡增加颗粒
vec3 grade(vec3 rgb, vec2 cell) {
	float gray = dot(rgb, vec3(0.2126, 0.7152, 0.0722)); //去掉色彩后对应的亮度
	vec3 adjusted = mix(vec3(gray), rgb, saturation) * brightness; //调整后的线性颜色
	adjusted = max((adjusted - 0.18) * contrast + 0.18, vec3(0.0));
	if (!posterize) { return adjusted; }

	float steps = float(max(2, levels) - 1); //相邻色阶间隔的数量
	vec3 perceptual = sqrt(clamp(adjusted, vec3(0.0), vec3(1.0))); //给暗部留出更多色阶
	vec3 reduced = floor(perceptual * steps + 0.5 + dither_at(cell) * dither_strength) / steps; //取整后的色阶
	return reduced * reduced;
}

//直接把平面顶点放到裁剪空间, 让平面铺满屏幕
void vertex() {
	POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}

//用屏幕坐标 uv 和逆投影矩阵 inv_projection 还原像素在相机空间的位置
vec3 view_point(vec2 uv, mat4 inv_projection) {
	float z = textureLod(depth_tex, uv, 0.0).r; //深度纹理里的原始值, 还不能直接当距离用
	vec4 p = inv_projection * vec4(uv * 2.0 - 1.0, z, 1.0); //逆投影得到的齐次坐标, 除以 w 才是三维位置
	return p.xyz / p.w;
}

//从屏幕坐标 uv 读取法线, 把各分量从 0 到 1 还原到 -1 到 1
vec3 view_normal(vec2 uv) {
	return textureLod(normal_tex, uv, 0.0).xyz * 2.0 - 1.0;
}

//用原色 base 和表面法线 n 给浅色白模分出四档明暗
vec3 porcelain(vec3 base, vec3 n) {
	float luma = dot(base, vec3(0.2126, 0.7152, 0.0722)); //按人眼对红绿蓝的敏感程度算出的亮度
	if (luma < dark_cutoff) { return base; } //保留眼睛等深色部位原来的颜色

	vec3 direction = light_direction / max(length(light_direction), 0.0001); //避免方向为零时除零
	float light = mix(min(luma, 1.0), dot(n, direction), light_weight); //综合表面朝向和原有亮度得到的明暗值
	vec3 tone = darkest; //先选最暗的颜色, 再按亮度逐档换成更亮的颜色
	if (light > shade_break) { tone = shade; }
	if (light > max(shade_break, mid_break)) { tone = midtone; }
	if (light > max(max(shade_break, mid_break), bright_break)) { tone = brightest; }
	return tone;
}

//判断像素的深度 depth 是否落在以 plane 为中心的角色层里
bool in_actor_layer(float depth, float plane) {
	return layer_enabled && abs(depth - plane) < layer_half_width;
}

//检查当前像素和上下左右四个像素, 算出外轮廓和内棱后输出颜色
void fragment() {
	vec2 uv = SCREEN_UV; //当前像素在屏幕上的纹理坐标
	vec3 base = textureLod(scene_tex, uv, 0.0).rgb; //还没加效果的原始颜色
	vec3 point = view_point(uv, INV_PROJECTION_MATRIX); //当前像素在相机空间的位置
	float center = -point.z; //当前像素沿相机前方的深度

	float plane = CAMERA_POSITION_WORLD.z - actor_z; //横版镜头朝向 -Z 时角色平面离相机的深度
	bool actor = in_actor_layer(center, plane); //当前像素是否属于角色层
	//编辑器里的相机可以斜着看, 这时要把位置换回世界坐标再比较 Z
	if (editor_world_band && layer_enabled) { actor = in_actor_layer((INV_VIEW_MATRIX * vec4(point, 1.0)).z, actor_z); }

	vec2 dx = vec2(1.0 / VIEWPORT_SIZE.x, 0.0); //水平移动一格的纹理坐标差
	vec2 dy = vec2(0.0, 1.0 / VIEWPORT_SIZE.y); //竖直移动一格的纹理坐标差
	vec2 offsets[8] = {dx, -dx, dy, -dy, dx+dy, dx-dy, -dx+dy, -dx-dy}; //先检查四边, 再检查斜角

	float outer = 0.0; //外轮廓标记, 1 表示这里要画外线
	float crease = 0.0; //累加相邻表面的法线差, 用来找内部转折
	bool internal = !layer_enabled || actor || !actor_only; //当前像素是否允许显示内棱
	bool need_normals = internal && (mode == 2 || mode == 4); //当前模式是否需要比较相邻法线
	vec3 n = view_normal(uv); //当前像素的表面法线

	int count = diagonal ? 8 : 4; //每圈需要检查的方向数
	for (int i = 0; i < count * outline_width; i++) { //i 是采样点编号
		bool near_cross = i < 4; //只有紧邻的四个方向参与内棱计算
		if (!near_cross && (actor || outer > 0.0)) { break; }
		vec2 q = uv + offsets[i % count] * float(1 + i / count); //相邻像素的纹理坐标
		vec3 adjacent = view_point(q, INV_PROJECTION_MATRIX); //相邻像素在相机空间的位置
		float neighbour = -adjacent.z; //相邻像素沿相机前方的深度
		float gap = center - neighbour; //两个像素的深度差, 正数说明邻居更靠近镜头
		bool nearby_actor = in_actor_layer(neighbour, plane); //相邻像素是否在角色层里
		if (editor_world_band && layer_enabled) { nearby_actor = in_actor_layer((INV_VIEW_MATRIX * vec4(adjacent, 1.0)).z, actor_z); }

		//线画在轮廓外面较远的像素上, 避免把手臂和腿本身画细
		if (!actor && (!layer_enabled || nearby_actor || !actor_only) && gap > depth_threshold) {
			outer = 1.0;
		}

		//只比较同一层而且深度接近的表面, 避免给轮廓再加一条亮边
		if (near_cross && need_normals && actor == nearby_actor && abs(gap) < depth_threshold) {
			vec3 other = view_normal(q); //相邻像素的表面法线
			float side = step(0.01, dot(n - other, bias)); //按法线差的方向选出需要提亮的一侧
			crease += max(0.0, 1.0 - dot(n, other)) * side;
		}
	}

	float inner = step(normal_threshold, crease) * (1.0 - outer); //内棱标记, 已经是外轮廓的位置不再提亮
	//result 是最终输出颜色, 先决定是否给白模分色, 再叠加边线
	vec3 result = (mode != 0 && toon && (actor || (!layer_enabled && textureLod(depth_tex, uv, 0.0).r > 0.0))) ? porcelain(base, n) : base;
	if (mode > 0 && mode < 3 && (actor || !layer_enabled)) {
		result = grade(result, floor(FRAGCOORD.xy));
	}
	if (mode == 2) { result += rim_color * highlight * inner; }
	if (mode != 0 && outline_enabled) { result = mix(result, ink, outer * shadow); }

	//调试时用黑白画面单独查看外轮廓或内棱
	if (mode == 3) { result = vec3(outer); }
	if (mode == 4) { result = vec3(inner); }
	ALBEDO = result;
}
