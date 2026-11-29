# Acorn player artwork

## Warrior sprite atlas and dialogue portrait

The atlas and portrait were made with built-in ImageGen using the project's supplied character concept as the identity reference. The ten motion rows are Idle, Walk, Run, Jump, Light Punch (Z), Heavy Punch (X), Root Thrust (A), Acorn Throw (S), Dash (D), and Hit/Death. Each row contains six frames. The 256 × 200 cells use 112 pixels per unit and a common pivot aligned to the player collider. Animation clips, their frame IDs, and the editable ObjectMaker controller retain their original bindings.

The generation prompts requested a three-quarter right-facing acorn warrior with the supplied cracked cap and crooked stalk, carved wooden face, leaf mantle, leather belt, bracers and boots. Three transparent six-column sheets covered locomotion, jump and melee/casting, and throw/dash/defeat. A background extraction pass removed white behind the locomotion frames. Separate thrown objects are rendered by the game's projectile prefab. The portrait prompt requested the same warrior in a transparent head-and-shoulders crop for EventSO dialogue.

AcornCombo.png adds two six-frame rows. The same warrior turns his rear shoulder into a cross and drives an uppercut upward for the finisher. Their 256 × 200 cells share the original sheet’s scale and pivot. The editable ObjectMaker attack graph binds the two rows to steps two and three of the light punch.

The effects below use the earlier pixel-art generation.

## Growing wood thrust

Output: WoodThrust.png

Prompt:

Use case: stylized-concept. Asset type: transparent 2D pixel-art WOOD SPEAR GROWTH effect sprite sheet for a living brown acorn hero. ONE sheet, EXACTLY 3 columns by 2 rows = six chronological frames, every cell same rectangle twice as wide as tall. A brown wooden root shoots horizontally to the RIGHT, bark-colored warm medium walnut brown, dark pixel outline, golden brown bark shading. No character, no arm, no ground. Every frame's branch begins at the SAME left-middle origin of its cell, grows in length to right; frame1 tiny pointed wooden bud, frame2 short branch, frame3 half-extended, frame4 long sharp wooden lance, frame5 fully extended jagged sharp branch with small branching thorns (mostly straight horizontal), frame6 fading splinters after retraction. The branch color is brown wood, NOT green energy, NOT fire. Crisp pixel clusters, limited warm dark-fantasy palette, readable silhouette. Pad every cell generously, no overlap, no borders, no numbers, no text. Genuinely transparent RGBA empty background, no baked checkerboard. 1536x1024 or landscape canvas with perfect 3x2 grid. This is a VFX animation asset, not concept art.

## Thrown acorn

Output: AcornProjectile.png

Prompt:

Create a production-ready transparent-background pixel-art VFX spritesheet for a dark fantasy side scrolling 2D game: a thrown golden-brown acorn, dark chocolate woody cap and short stem. NO face or limbs, just a small acorn projectile. EXACTLY 6 distinct frames in a single horizontal row, evenly spaced nonoverlapping equal-size cells, object centered in each cell with generous transparent padding. Frames show a complete tumbling rotation from upright through diagonal, sideways, upside-down and back. Identical acorn size, clustered crisp pixels, limited warm brown, ochre and amber palette, softly lit edges but no bloom, no antialias blur, no floor or cast shadow, no background, no text, no guides or grid. High-quality game asset with truly transparent alpha.


