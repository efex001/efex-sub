// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL
// Efex Sub: altyazı okuma bölgesi ve Türkçe altyazı görünümü ayarları

package com.metallic.chiaki.efex

import android.content.Context
import kotlin.math.max

class EfexSettings(
	/** Okuma bölgesinin üst ve alt kenarı, görüntü yüksekliğinin oranı olarak (0 = üst, 1 = alt) */
	var regionTop: Float = DEFAULT_REGION_TOP,
	var regionBottom: Float = DEFAULT_REGION_BOTTOM,
	/** Okuma bölgesinin genişliği, ortalanmış (1 = tam genişlik) */
	var regionWidth: Float = DEFAULT_REGION_WIDTH,
	/** Türkçe altyazının görüntünün altından yüksekliği, görüntü yüksekliğinin oranı */
	var subtitleBottom: Float = DEFAULT_SUBTITLE_BOTTOM,
	var textSizeSp: Int = DEFAULT_TEXT_SIZE,
	/** Altyazı kutusunun koyuluğu, 0..1 */
	var backgroundAlpha: Float = DEFAULT_BG_ALPHA,
	var enabled: Boolean = true,
	var showStatus: Boolean = false,
	/** Türkçe dublaj (beta) */
	var dubEnabled: Boolean = false,
	/** Dublaj konuşurken oyun sesinin seviyesi, 0..1 */
	var dubGameVolume: Float = DEFAULT_DUB_GAME_VOLUME,
	/** Açılınca son oynanan PS5'e kendiliğinden bağlan */
	var autoStart: Boolean = true,
	/** Altyazının yerini kendisi bulsun */
	var autoRegion: Boolean = true,
	/** Otomatik bulma bitti, bölge ayarlandı */
	var regionLocked: Boolean = false,
	/** Yoldan geçenlerin (Local, Locals, Cop…) altyazısı da gösterilsin */
	var showCrowd: Boolean = true,
	/** Yoldan geçenler her zaman seslendirilsin (Lucia/Jason ile konuşanlar zaten seslendirilir) */
	var dubCrowd: Boolean = false
)
{
	val regionLeft: Float get() = (1f - regionWidth) / 2f
	val regionRight: Float get() = 1f - regionLeft

	companion object
	{
		const val DEFAULT_REGION_TOP = 0.68f
		const val DEFAULT_REGION_BOTTOM = 0.97f
		const val DEFAULT_REGION_WIDTH = 0.76f
		const val DEFAULT_SUBTITLE_BOTTOM = 0.05f
		const val DEFAULT_TEXT_SIZE = 24
		const val DEFAULT_BG_ALPHA = 0.9f
		const val DEFAULT_DUB_GAME_VOLUME = 0.25f

		private const val PREFS = "efex_sub_settings"

		fun load(context: Context): EfexSettings
		{
			val p = context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
			return EfexSettings(
				regionTop = p.getFloat("regionTop", DEFAULT_REGION_TOP),
				regionBottom = p.getFloat("regionBottom", DEFAULT_REGION_BOTTOM),
				regionWidth = p.getFloat("regionWidth", DEFAULT_REGION_WIDTH),
				subtitleBottom = p.getFloat("subtitleBottom", DEFAULT_SUBTITLE_BOTTOM),
				textSizeSp = p.getInt("textSizeSp", DEFAULT_TEXT_SIZE),
				backgroundAlpha = p.getFloat("backgroundAlpha", DEFAULT_BG_ALPHA),
				enabled = p.getBoolean("enabled", true),
				showStatus = p.getBoolean("showStatus", false),
				dubEnabled = p.getBoolean("dubEnabled", false),
				dubGameVolume = p.getFloat("dubGameVolume", DEFAULT_DUB_GAME_VOLUME),
				autoStart = p.getBoolean("autoStart", true),
				autoRegion = p.getBoolean("autoRegion", true),
				regionLocked = p.getBoolean("regionLocked", false),
				showCrowd = p.getBoolean("showCrowd", true),
				dubCrowd = p.getBoolean("dubCrowd", false)
			).also {
				// 0.8.5: GTA 6'da uzun replikler genişti, kenarları kesiliyordu: okuma alanı bir kez genişletilir
				if(p.getInt("scanVersion", 0) < 3)
				{
					if(it.autoRegion)
						it.regionWidth = max(it.regionWidth, 0.9f)
					p.edit().putInt("scanVersion", 3).putFloat("regionWidth", it.regionWidth).apply()
				}
				it.sanitize()
			}
		}
	}

	fun sanitize()
	{
		regionTop = regionTop.coerceIn(0f, 0.95f)
		regionBottom = regionBottom.coerceIn(regionTop + 0.05f, 1f)
		regionWidth = regionWidth.coerceIn(0.3f, 1f)
		subtitleBottom = subtitleBottom.coerceIn(0f, 0.6f)
		textSizeSp = textSizeSp.coerceIn(14, 48)
		backgroundAlpha = backgroundAlpha.coerceIn(0f, 1f)
		dubGameVolume = dubGameVolume.coerceIn(0f, 1f)
	}

	fun save(context: Context)
	{
		sanitize()
		context.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
			.putFloat("regionTop", regionTop)
			.putFloat("regionBottom", regionBottom)
			.putFloat("regionWidth", regionWidth)
			.putFloat("subtitleBottom", subtitleBottom)
			.putInt("textSizeSp", textSizeSp)
			.putFloat("backgroundAlpha", backgroundAlpha)
			.putBoolean("enabled", enabled)
			.putBoolean("showStatus", showStatus)
			.putBoolean("dubEnabled", dubEnabled)
			.putFloat("dubGameVolume", dubGameVolume)
			.putBoolean("autoStart", autoStart)
			.putBoolean("autoRegion", autoRegion)
			.putBoolean("regionLocked", regionLocked)
			.putBoolean("showCrowd", showCrowd)
			.putBoolean("dubCrowd", dubCrowd)
			.apply()
	}

	fun copy() = EfexSettings(regionTop, regionBottom, regionWidth, subtitleBottom, textSizeSp, backgroundAlpha, enabled, showStatus,
		dubEnabled, dubGameVolume, autoStart, autoRegion, regionLocked, showCrowd, dubCrowd)

	/** Otomatik bulma bölgeyi aramaya devam ediyor mu */
	val scanning: Boolean get() = autoRegion && !regionLocked
}
