// SPDX-License-Identifier: LicenseRef-AGPL-3.0-only-OpenSSL
// Efex Sub: altyazı metni mantığının testleri (Windows sürümündeki SelfTest ile aynı durumlar)

package com.metallic.chiaki.efex

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TextLogicTest
{
	private fun same(a: String, b: String) = TextUtil.sameLine(TextUtil.keyOf(a), TextUtil.keyOf(b))

	@Test fun keyAndSimilar()
	{
		assertEquals("get in now", TextUtil.keyOf("Get in, NOW!"))
		assertTrue(TextUtil.similar(TextUtil.keyOf("Get in the car, we need to go."), TextUtil.keyOf("Get in the car. we need to qo")))
		assertFalse(TextUtil.similar(TextUtil.keyOf("Get in the car."), TextUtil.keyOf("Where is the money?")))
	}

	@Test fun speakerNames()
	{
		val a = SpeakerName.split("LUCIA: Get in the car.")
		assertEquals("Lucia", a.name)
		assertEquals("Get in the car.", a.line)
		assertFalse(a.generic)
		val b = SpeakerName.split("Cop: Hands up!")
		assertEquals("Polis", b.name)
		assertTrue(b.generic)
		assertNull(SpeakerName.split("Listen: we need to go.").name)
	}

	@Test fun twoSpeakers()
	{
		val two = SpeakerName.splitAll("Lucia: My bad. Locals: Hey, kid, do we know you?")
		assertEquals(2, two.size)
		assertEquals("Lucia", two[0].name)
		assertEquals("Yerliler", two[1].name)
		assertTrue(two[1].line.startsWith("Hey"))
		val one = SpeakerName.splitAll("Lucia: Okay. Listen: we go now.")
		assertEquals(1, one.size)
		assertEquals("Lucia", one[0].name)
		val spa = SpeakerName.splitAll("Worker: Fuck outta my face. In Spanish: Fuck you!")
		assertEquals(1, spa.size)
		assertEquals("İşçi", spa[0].name)
	}

	@Test fun cleaning()
	{
		assertEquals("enjoy niy vacatioK fryou", TextUtil.clean("enjoy niy vacatioK•ÅÜfryou"))
		assertEquals("Yerliler", SpeakerName.split(TextUtil.clean("Locals:'l'm just trying to enjoy my vacation")).name)
		assertEquals("Crazy bitch.", SpeakerName.split("Workers: In Spanish: Crazy bitch.").line)
		assertTrue(SpeakerName.isNameOnly("Lucia:"))
		assertFalse(SpeakerName.isNameOnly("Lucia: Hi."))
	}

	@Test fun sameLineNoise()
	{
		assertTrue(same("Locals: I'm just trying to enjoy my vacation, if you don't mind...", "Locals: I'm just trying to enjoy vacationiLyou d.bn't mind..."))
		assertTrue(same("Lucia: I feel you", "Lucia: I feel you, all good."))
		assertFalse(same("Lucia: I feel you, all good.", "Locals: Are you kidding me?"))
		assertTrue(same("Morning, y'all.", "I uc ia . Morning, y'all."))
		assertTrue(same("wcgrker ; Not today, man.", "Not today, man."))
	}

	@Test fun nameRepair()
	{
		assertTrue(SpeakerName.fixName("ILbcaI: In fact, I want it to be!").startsWith("Local: In fact"))
		assertEquals("Lucia: Hi there.", SpeakerName.fixName("Lucia: Hi there."))
		assertEquals("Lucas: Hi.", SpeakerName.fixName("Lucas: Hi."))
		assertEquals("Lucia: All good?", SpeakerName.fixName("I ucia All good?"))
		assertEquals("Lucia: Yeah, you got it.", SpeakerName.fixName("lncia Yeah, you got it."))
		assertEquals("Well, take it easy.", SpeakerName.fixName("I Well, take it easy."))
		assertEquals("Real American right here.", SpeakerName.fixName("-r Real American right here."))
		assertEquals("I need a ride.", SpeakerName.fixName("I need a ride."))
		assertEquals("Lucia, come on.", SpeakerName.fixName("Lucia, come on."))
		assertEquals("İşçi", SpeakerName.split(SpeakerName.fixName("worker: Don't even try it.")).name)
		val wk = SpeakerName.split(SpeakerName.fixName("Workers In Spanish: What? You need something?"))
		assertEquals("İşçiler", wk.name)
		assertEquals("What? You need something?", wk.line)
	}

	@Test fun shortLines()
	{
		assertTrue(TextUtil.looksFinished("Hey."))
		assertTrue(TextUtil.quality("Hey.") >= 0.9)
		assertFalse(TextUtil.looksFinished("Yanitla"))
	}
}
